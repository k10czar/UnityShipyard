using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace K10.Shipyard
{
    /// <summary>
    /// The manual way a build reaches Steam, from the editor that builds (K10 → 🚀 Shipyard → Build &amp;
    /// Upload): builds the active build profile into its own folder, checks it, copies only what ships into a ship
    /// folder (debug symbols and Unity's do-not-ship folders stay behind for crash reports), then runs steamcmd with a
    /// generated app build script, showing its progress. steamcmd logs in with the login it cached the first time the
    /// account signed in by hand (LoginInTerminal): Unity never sees a password or a Steam Guard code. Every build,
    /// upload, move and deletion is recorded in ShipLog/. Project-specific steps (an obfuscator, Addressables) come
    /// from IShipyardExtension classes in their own assemblies.
    /// </summary>
    public static class Shipyard
    {
        // left out of what ships: debug symbols, Unity's backup and debug folders, the dev AppID file. Unity names the
        // folders differently across versions (…_ButDontShipItWithYourGame, …_BurstDebugInformation_DoNotShip): any
        // folder whose name says so stays out
        static readonly string[] NotShippedFolderWords = { "DontShip", "DoNotShip" };
        static bool NotShippedFolder( string name ) => NotShippedFolderWords.Any( w => name.IndexOf( w, StringComparison.OrdinalIgnoreCase ) >= 0 );
        static readonly string[] NotShippedFiles = { ".pdb" };
        static readonly string[] NotShippedNames = { "steam_appid.txt" };

        // a build folder: build/ is what goes to Steam, debug/ what Unity made beside it that must not ship (symbols,
        // the IL2CPP C++). Builds made before held Unity's whole output in build/ and a copy of what ships in ship/
        const string SHIP_FOLDER = "build";
        const string DEBUG_FOLDER = "debug";
        const string LEGACY_SHIP_FOLDER = "ship";
        // where a build's debug folder waits under the backup root, out of the build list
        const string PARKED_DEBUG_ROOT = "ShipDebug";
        // a build_info.txt line: the build was made but what ships failed its check
        const string CHECK_FAILED = "check failed";

        public struct Build
        {
            public string folder;     // the whole build folder
            public string ship;       // what goes to Steam
            public string debug;      // what must not ship (debug symbols, the IL2CPP C++); may not exist
            public string parked;     // the debug folder moved to the backup root, when it is there
            public bool legacy;       // made before debug/: build/ holds Unity's whole output, ship/ a copy of what ships
            public string description;
            public List<string> tags;
            public List<ShipMetric> metrics;

            /// <summary>A metric by name (total, player, addressables, shaders...), or null.</summary>
            public ShipMetric Metric( string name ) => metrics?.FirstOrDefault( m => m.name == name );

            // "0.1.0 (26120118KD) obf ..." → the version and the build code
            public string Version => description?.Split( ' ' ).FirstOrDefault() ?? "?";
            public string Code { get { var m = Regex.Match( description ?? "", @"\(([\w-]+)\)" ); return m.Success ? m.Groups[1].Value : "?"; } }
            public string Name => $"{Version} · {Code}";
        }

        // ---------- checks ----------

        /// <summary>Every condition a ship build needs, passed or not (the extensions' too).</summary>
        public static List<ShipCheck> Checks()
        {
            var checks = new List<ShipCheck>();
            void Add( string label, bool ok, string fix, bool forUpload = false ) => checks.Add( new ShipCheck { label = label, ok = ok, fix = fix, forUpload = forUpload } );
            var profile = BuildProfile.GetActiveBuildProfile();
            var machine = ShipyardMachine.instance;
            var project = ShipyardProject.instance;

            Add( "Editor idle", !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && !EditorUtility.scriptCompilationFailed, "Leave play mode and let the scripts compile." );
            Add( "Windows x64 profile", profile != null && EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64, "Activate a Windows build profile (Build Profiles…)." );
            Add( "IL2CPP", PlayerSettings.GetScriptingBackend( UnityEditor.Build.NamedBuildTarget.Standalone ) == ScriptingImplementation.IL2CPP, "Player Settings → Scripting Backend: IL2CPP (Mono ships readable .NET code)." );
            Add( "Release build", !EditorUserBuildSettings.development, "Turn off Development Build: it ships debugging hooks and a profiler port." );
            foreach( var extension in ShipyardExtensions.Active ) extension.AddChecks( checks );
            if( !string.IsNullOrWhiteSpace( project.uploadDefine ) )
                Add( $"Upload profile ({project.uploadDefine.Trim()})", profile != null && profile.scriptingDefines.Contains( project.uploadDefine.Trim() ), $"Activate the build profile that defines {project.uploadDefine.Trim()}.", true );
            Add( "Steam AppID", project.appId != 0, "Type the AppID (Steamworks → App Admin).", true );
            Add( "Windows depot", project.depotId != 0, "Type the depot ID (Steamworks → SteamPipe → Depots).", true );
            Add( "steamcmd.exe", File.Exists( ShipyardGlobal.SteamCmd ), "Pick steamcmd.exe below.", true );
            Add( "Steam account", !string.IsNullOrWhiteSpace( ShipyardGlobal.Account ), "Type the account that uploads below.", true );
            Add( "Branch is not default", !string.Equals( project.branch?.Trim(), "default", StringComparison.OrdinalIgnoreCase ), "Steam refuses to set the default branch live from a script: leave it empty and set it live in Steamworks.", true );
            return checks;
        }

        public static List<string> Problems( bool upload ) =>
            Checks().Where( c => !c.ok && ( upload || !c.forUpload ) )
                .Select( c => $"{c.label}: {c.fix}{( c.items != null && c.items.Count > 0 ? $" ({string.Join( ", ", c.items.Take( 8 ) )}{( c.items.Count > 8 ? "…" : "" )})" : "" )}" ).ToList();

        // ---------- build ----------

        /// <summary>Builds the active profile into a new folder and prepares what ships; null when the build or its check failed.</summary>
        public static Build? BuildPlayer()
        {
            // read before the version is raised: that change is the build's own, not an uncommitted one in its code
            var git = Git();
            var code = BuildStamp.Make();
            var previous = PlayerSettings.bundleVersion;
            var raise = ShipyardMachine.instance.raisePatch;
            if( raise ) BuildStamp.Bump( 2 );
            Build? build = null;
            try { return build = BuildAtVersion( git, code ); }
            finally
            {
                // failed or cancelled: the number is not spent
                if( raise && build == null )
                {
                    PlayerSettings.bundleVersion = previous;
                    AssetDatabase.SaveAssets();
                    Debug.Log( $"🏷️ Version back to {previous.Paint( ShipText.NUMBER )}: no build was made" );
                }
            }
        }

        static Build? BuildAtVersion( (string hash, bool dirty) git, string code )
        {
            var started = DateTime.Now;
            var releaseSettings = CaptureReleaseSettings();
            var profile = BuildProfile.GetActiveBuildProfile();
            var machine = ShipyardMachine.instance;
            var project = ShipyardProject.instance;
            BuildStamp.Pending = code;

            var context = new ShipBuildContext { started = DateTime.UtcNow };
            var extensions = ShipyardExtensions.Active.ToList();
            BuildReport report;
            var logMark = ShipShaderReport.Mark();
            try
            {
                foreach( var extension in extensions ) extension.BeforeBuild( context );
                var tags = context.tags.Count > 0 ? "_" + string.Join( "_", context.tags ) : "";
                // the code leads (time order when sorted) and holds the commit and the dirty count
                var name = $"{code}_{Sanitize( profile.name )}{tags}";
                // two builds in the same hour on one machine share a code: the folder gets the minutes too
                if( Directory.Exists( Path.Combine( machine.outputRoot, name ) ) ) name += started.ToString( "_mm" );
                context.folder = Path.GetFullPath( Path.Combine( machine.outputRoot, name ) );
                Directory.CreateDirectory( Path.Combine( context.folder, SHIP_FOLDER ) );

                // the player build holds the Addressables content build (it runs first, inside it)
                var playerStarted = DateTime.Now;
                report = BuildPipeline.BuildPlayer( new BuildPlayerWithProfileOptions
                {
                    buildProfile = profile,
                    locationPathName = Path.Combine( context.folder, SHIP_FOLDER, project.Exe ),
                } );
                context.metrics.Add( new ShipMetric( "player", ( DateTime.Now - playerStarted ).TotalSeconds, "s" ) );
            }
            finally
            {
                foreach( var undo in context.restore )
                {
                    try { undo(); }
                    catch( Exception e ) { Debug.LogException( e ); }
                }
            }

            var build = new Build
            {
                folder = context.folder,
                ship = Path.Combine( context.folder, SHIP_FOLDER ),
                debug = Path.Combine( context.folder, DEBUG_FOLDER ),
                description = $"{PlayerSettings.bundleVersion} ({code}) {string.Join( " ", context.tags )} {profile.name}".Replace( "  ", " " ),
                tags = context.tags.ToList(),
            };
            context.succeeded = report.summary.result == BuildResult.Succeeded;
            var seconds = ( DateTime.Now - started ).TotalSeconds;
            File.WriteAllText( Path.Combine( build.folder, "build_info.txt" ),
                $"{build.description}\ncommit {git.hash}{( git.dirty ? " with uncommitted changes" : "" )}\ntags {string.Join( " ", build.tags )}\nresult {report.summary.result}, {report.summary.totalErrors} errors, {report.summary.totalWarnings} warnings, {seconds:N0} s\n" );
            var shaderMinutes = ShipShaderReport.Write( build.folder, logMark );
            if( shaderMinutes >= 0 ) context.metrics.Add( new ShipMetric( "shaders", shaderMinutes, "CPU min" ) );
            foreach( var extension in extensions ) extension.AfterBuild( context );
            if( !context.succeeded )
            {
                Debug.LogError( $"🚀 Build {report.summary.result.ToString().Paint( ShipText.BAD )}: {report.summary.totalErrors.ToString().Paint( ShipText.NUMBER )} errors ({build.folder})" );
                return null;
            }

            var stageStarted = DateTime.Now;
            SetAside( build.ship, build.debug );
            context.metrics.Add( new ShipMetric( "ship folder", ( DateTime.Now - stageStarted ).TotalSeconds, "s" ) );
            var problems = context.problems.ToList();
            problems.AddRange( CheckShipFolder( build.ship ) );
            foreach( var extension in extensions ) extension.CheckShipFolder( build.ship, problems );
            if( problems.Count > 0 )
            {
                foreach( var problem in problems ) Debug.LogError( $"🚀 Ship check: {problem}" );
                File.AppendAllText( Path.Combine( build.folder, "build_info.txt" ), string.Concat( problems.Select( p => $"{CHECK_FAILED} {p}\n" ) ) );
                return null;
            }

            // the whole ship build, from the first step (Addressables included) to a checked ship folder
            seconds = ( DateTime.Now - started ).TotalSeconds;
            context.metrics.Insert( 0, new ShipMetric( "total", seconds, "s" ) );
            // what changed since the build before it (ShipDiff): kept beside the build, never computed again
            var diffStarted = DateTime.Now;
            if( ShipDiff.AtBuild( build ) != null ) context.metrics.Add( new ShipMetric( "diff", ( DateTime.Now - diffStarted ).TotalSeconds, "s" ) );
            File.AppendAllText( Path.Combine( build.folder, "build_info.txt" ), string.Concat( context.metrics.Select( m => FormattableString.Invariant( $"metric {m.name.Replace( ' ', '_' )} {m.value:0.##} {m.unit}\n" ) ) ) );
            build.metrics = context.metrics.ToList();
            machine.lastShipFolder = build.folder;
            machine.Save();
            RecordBuild( build, git, releaseSettings );
            Debug.Log( $"🚀 Build {"ready".Paint( ShipText.GOOD )} in {$"{seconds / 60:N1} min".Paint( ShipText.NUMBER )}: {build.description.Paint( ShipText.NAME )}, {SizeText( build.ship ).Paint( ShipText.NUMBER )} ({build.ship})\n⏱️ {string.Join( " · ", build.metrics.Skip( 1 ).Select( m => $"{m.name} {m.ToString().Paint( ShipText.NUMBER )}" ) )}" );
            return build;
        }

        /// <summary>The build last made on this machine, if its folder is still there.</summary>
        public static Build? Last() => FromFolder( ShipyardMachine.instance.lastShipFolder );

        // moves debug symbols, Unity's do-not-ship folders and the dev AppID file out of what ships, keeping their
        // relative paths: renames on one drive, nothing copied
        static void SetAside( string ship, string debug )
        {
            void Out( string path, bool isFolder )
            {
                var target = Path.Combine( debug, path.Substring( ship.Length + 1 ) );
                Directory.CreateDirectory( Path.GetDirectoryName( target ) );
                if( isFolder ) Directory.Move( path, target );
                else File.Move( path, target );
            }
            // shortest first: a do-not-ship folder inside another one goes with its parent
            foreach( var folder in Directory.GetDirectories( ship, "*", SearchOption.AllDirectories ).Where( d => NotShippedFolder( Path.GetFileName( d ) ) ).OrderBy( d => d.Length ).ToList() )
                if( Directory.Exists( folder ) ) Out( folder, true );
            foreach( var file in Directory.GetFiles( ship, "*", SearchOption.AllDirectories ) )
                if( NotShippedFiles.Any( e => file.EndsWith( e, StringComparison.OrdinalIgnoreCase ) )
                    || NotShippedNames.Any( n => Path.GetFileName( file ).Equals( n, StringComparison.OrdinalIgnoreCase ) ) )
                    Out( file, false );
        }

        /// <summary>What must never reach players, found in a ship folder (empty: none).</summary>
        static List<string> ForbiddenInShip( string ship )
        {
            var problems = new List<string>();
            if( !Directory.Exists( ship ) ) return problems;
            foreach( var folder in Directory.GetDirectories( ship, "*", SearchOption.AllDirectories ).Where( d => NotShippedFolder( Path.GetFileName( d ) ) ) )
                problems.Add( $"{folder.Substring( ship.Length + 1 )} would ship (Unity's do-not-ship folder)" );
            foreach( var name in NotShippedNames )
                if( Directory.GetFiles( ship, name, SearchOption.AllDirectories ).Any() ) problems.Add( $"{name} would ship" );
            if( Directory.GetFiles( ship, "*.pdb", SearchOption.AllDirectories ).Any() ) problems.Add( "debug symbols (.pdb) would ship" );
            return problems;
        }

        /// <summary>What is wrong with a ship folder (empty: fine).</summary>
        static List<string> CheckShipFolder( string ship )
        {
            var project = ShipyardProject.instance;
            var data = project.DataFolder;
            var problems = ForbiddenInShip( ship );
            void Need( string relative, string why ) { if( !File.Exists( Path.Combine( ship, relative ) ) ) problems.Add( $"missing {relative}: {why}" ); }
            Need( project.Exe, "the game" );
            Need( "UnityPlayer.dll", "the engine" );
            Need( "GameAssembly.dll", "the IL2CPP game code" );
            Need( $"{data}/il2cpp_data/Metadata/global-metadata.dat", "IL2CPP metadata" );
            if( !string.IsNullOrWhiteSpace( project.uploadDefine ) && BuildProfile.GetActiveBuildProfile()?.scriptingDefines.Contains( project.uploadDefine.Trim() ) == true )
                Need( $"{data}/Plugins/x86_64/steam_api64.dll", "Steamworks" );
            if( File.Exists( Path.Combine( ship, data, "Managed", "Assembly-CSharp.dll" ) ) )
                problems.Add( "Assembly-CSharp.dll is in the build: it is a Mono build, readable by any .NET decompiler" );
            return problems;
        }

        // ---------- upload ----------

        static Process upload;
        static string uploadLog;
        static readonly StringBuilder logText = new StringBuilder();
        static readonly object logLock = new object();
        static readonly Queue<string> tail = new Queue<string>();
        static string lastLine = "";
        static bool needsLogin;
        static string uploadedBuild;
        static Build uploading;
        public static bool Uploading => upload != null;
        public static float Progress { get; private set; }
        public static string Status { get; private set; } = "";
        public static bool? LastUploadSucceeded { get; private set; }

        /// <summary>steamcmd's last lines, newest last.</summary>
        public static string[] Tail { get { lock( logLock ) return tail.ToArray(); } }

        /// <summary>Starts steamcmd on a ship folder: async, with a cancelable progress bar.</summary>
        public static void Upload( Build build )
        {
            if( Uploading ) return;
            var project = ShipyardProject.instance;
            var machine = ShipyardMachine.instance;
            // what uploading needs (the build itself was checked when it was made)
            var problems = Checks().Where( c => c.forUpload && !c.ok && !c.label.StartsWith( "Upload profile" ) ).Select( c => $"{c.label}: {c.fix}" ).ToList();
            if( !File.Exists( Path.Combine( build.ship, project.DataFolder, "Plugins", "x86_64", "steam_api64.dll" ) ) ) problems.Add( "This build has no Steamworks (steam_api64.dll): build it with the Steam profile." );
            // checked again at upload: a build staged by an older version of this tool may hold what must not ship
            problems.AddRange( ForbiddenInShip( build.ship ).Select( p => $"{p}: build again (or delete it from {build.ship}) before uploading" ) );
            if( problems.Count > 0 ) { EditorUtility.DisplayDialog( "Steam upload", string.Join( "\n\n", problems ), "OK" ); return; }

            var steamFolder = Path.Combine( build.folder, "steam" );
            Directory.CreateDirectory( Path.Combine( steamFolder, "output" ) );
            var script = Path.Combine( steamFolder, $"app_build_{project.appId}.vdf" );
            File.WriteAllText( script, AppBuildScript( build, steamFolder, project ) );
            uploadLog = Path.Combine( steamFolder, "upload.log" );
            uploading = build;

            var start = new ProcessStartInfo( ShipyardGlobal.SteamCmd, $"+login {ShipyardGlobal.Account.Trim()} +run_app_build \"{script}\" +quit" )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                WorkingDirectory = Path.GetDirectoryName( ShipyardGlobal.SteamCmd ),
                StandardOutputEncoding = Encoding.UTF8,
            };
            lock( logLock ) { logText.Clear(); tail.Clear(); }
            lastLine = "Starting steamcmd...";
            Progress = 0;
            needsLogin = false;
            uploadedBuild = null;
            LastUploadSucceeded = null;
            upload = new Process { StartInfo = start, EnableRaisingEvents = true };
            upload.OutputDataReceived += ( _, e ) => Received( e.Data );
            upload.ErrorDataReceived += ( _, e ) => Received( e.Data );
            upload.Start();
            // nothing will ever be typed: a prompt for a password or a code fails at once instead of waiting
            upload.StandardInput.Close();
            upload.BeginOutputReadLine();
            upload.BeginErrorReadLine();
            AssemblyReloadEvents.beforeAssemblyReload += KillOnReload;
            EditorApplication.LockReloadAssemblies();
            EditorApplication.update += Watch;
            Debug.Log( $"🚀 Uploading {build.description.Paint( ShipText.NAME )} to Steam{( string.IsNullOrWhiteSpace( project.branch ) ? "" : $", live on {project.branch.Trim().Paint( ShipText.NAME )}" )}" );
        }

        /// <summary>Stops the upload under way.</summary>
        public static void CancelUpload()
        {
            try { upload?.Kill(); } catch( InvalidOperationException ) { }
            Debug.LogWarning( $"🚀 Steam upload {"cancelled".Paint( ShipText.WARN )}" );
        }

        static string AppBuildScript( Build build, string steamFolder, ShipyardProject project )
        {
            static string Quote( string s ) => "\"" + s.Replace( "\\", "\\\\" ).Replace( "\"", "'" ) + "\"";
            var branch = project.branch?.Trim() ?? "";
            return $@"""AppBuild""
{{
	""AppID"" ""{project.appId}""
	""Desc"" {Quote( build.description )}
	""ContentRoot"" {Quote( build.ship )}
	""BuildOutput"" {Quote( Path.Combine( steamFolder, "output" ) )}
	""SetLive"" {Quote( branch )}
	""Depots""
	{{
		""{project.depotId}""
		{{
			""FileMapping""
			{{
				""LocalPath"" ""*""
				""DepotPath"" "".""
				""recursive"" ""1""
			}}
		}}
	}}
}}
";
        }

        static readonly Regex Percent = new Regex( @"(\d{1,3}(?:\.\d+)?)\s*%" );
        static readonly Regex BuildId = new Regex( @"BuildID\s+(\d+)" );

        // steamcmd's output, on its reading thread
        static void Received( string line )
        {
            if( string.IsNullOrWhiteSpace( line ) ) return;
            lock( logLock )
            {
                logText.AppendLine( line );
                tail.Enqueue( line.Trim() );
                while( tail.Count > 6 ) tail.Dequeue();
            }
            lastLine = line.Trim();
            var percent = Percent.Match( line );
            if( percent.Success && float.TryParse( percent.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value ) ) Progress = Mathf.Clamp01( value / 100f );
            if( line.IndexOf( "password", StringComparison.OrdinalIgnoreCase ) >= 0 || line.IndexOf( "Steam Guard", StringComparison.OrdinalIgnoreCase ) >= 0
                || line.IndexOf( "Two-factor", StringComparison.OrdinalIgnoreCase ) >= 0 || line.IndexOf( "cached credentials", StringComparison.OrdinalIgnoreCase ) >= 0 )
                needsLogin = true;
            var id = BuildId.Match( line );
            if( id.Success ) uploadedBuild = id.Groups[1].Value;
        }

        static void Watch()
        {
            Status = lastLine;
            if( upload == null ) return;
            if( !upload.HasExited )
            {
                if( EditorUtility.DisplayCancelableProgressBar( "☁️ Uploading to Steam", lastLine, Progress ) ) CancelUpload();
                return;
            }

            upload.WaitForExit();
            var code = upload.ExitCode;
            upload.Dispose();
            upload = null;
            EditorApplication.update -= Watch;
            AssemblyReloadEvents.beforeAssemblyReload -= KillOnReload;
            EditorApplication.UnlockReloadAssemblies();
            EditorUtility.ClearProgressBar();
            string text;
            lock( logLock ) text = logText.ToString();
            File.WriteAllText( uploadLog, text );

            LastUploadSucceeded = code == 0 && text.Contains( "Successfully finished" );
            if( LastUploadSucceeded == true )
            {
                Record( "upload", uploading, uploadedBuild );
                Status = $"Uploaded: BuildID {uploadedBuild}";
                Debug.Log( $"🚀 Steam upload {"finished".Paint( ShipText.GOOD )}: BuildID {( uploadedBuild ?? "?" ).Paint( ShipText.NUMBER )} ({uploadLog})" );
            }
            else if( needsLogin )
            {
                Status = "steamcmd needs you to log in once";
                Debug.LogError( $"🚀 Steam upload {"stopped".Paint( ShipText.BAD )}: steamcmd has no saved login for this account. Log in once in the terminal (Shipyard window → Log in to steamcmd), then upload again. ({uploadLog})" );
                if( EditorUtility.DisplayDialog( "Steam upload", "steamcmd has no saved login for this account.\n\nLog in once in a terminal (password and Steam Guard are typed there, never in Unity), then upload again.", "Open the terminal", "Later" ) )
                    LoginInTerminal();
            }
            else
            {
                Status = $"Upload failed (exit {code}): {lastLine}";
                Debug.LogError( $"🚀 Steam upload {"failed".Paint( ShipText.BAD )} (exit {code.ToString().Paint( ShipText.NUMBER )}): {lastLine} ({uploadLog})" );
            }
        }

        static void KillOnReload()
        {
            try { upload?.Kill(); } catch( InvalidOperationException ) { }
        }

        /// <summary>
        /// Opens a terminal with steamcmd logging in to the account: the password and the Steam Guard code are typed
        /// there, and steamcmd keeps the login (in its own config folder) for the uploads after it.
        /// </summary>
        public static void LoginInTerminal()
        {
            var machine = ShipyardMachine.instance;
            if( !File.Exists( ShipyardGlobal.SteamCmd ) || string.IsNullOrWhiteSpace( ShipyardGlobal.Account ) ) { EditorUtility.DisplayDialog( "steamcmd", "Set steamcmd.exe and the account first.", "OK" ); return; }
            Process.Start( new ProcessStartInfo( "cmd.exe", $"/k \"\"{ShipyardGlobal.SteamCmd}\" +login {ShipyardGlobal.Account.Trim()}\"" )
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName( ShipyardGlobal.SteamCmd ),
            } );
        }

        // ---------- ship log ----------

        /// <summary>
        /// One event of a build's life, one file in ShipLog/ (committed, so every clone, even another one on this
        /// machine, knows what was built, where it lies and what went up): built, uploaded, moved, deleted. One file
        /// each, so two clones' records merge without conflicts. Times are UTC (ISO 8601) in the file and shown in
        /// local time. The path is absolute on the machine named beside it.
        /// </summary>
        [Serializable]
        public class ShipRecord
        {
            public string kind;           // build, upload, move, delete
            public string utc;
            public string version;
            public string code;
            public string description;
            public string commit;
            public bool dirty;
            public string[] tags;
            public string machine;
            public string path;           // the build folder (after a move, its new place)
            public string fromPath;       // a move's old place
            public long sizeMB;
            public uint appId;
            public uint depotId;
            public string branch;
            public string steamBuildId;
            public string gitTag;         // the tag on the commit the build came from
            public ShipMetric[] metrics;  // how long the build took and its parts (total, addressables, player, shaders...)
            public string diffFrom;       // a build record: the build it was compared with (ShipDiff), its code
            public long diffBytes;        // what changed since it (what a player downloads, before Steam's compression)
            public int diffFiles;         // how many files changed, were added or removed

            public DateTime Local => DateTime.TryParse( utc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var time ) ? time.ToLocalTime() : DateTime.MinValue;
            public bool OnThisMachine => machine == Environment.MachineName;
        }

        public const string LOG_FOLDER = "ShipLog";

        /// <summary>Writes one ShipLog record about a build (and commits and pushes it alone, when set to).</summary>
        const string PlayerSettingsPath = "ProjectSettings/ProjectSettings.asset";
        const string ShipyardSettingsPath = "ProjectSettings/Shipyard.asset";
        static readonly Regex VersionLine = new Regex( @"(?m)^  bundleVersion: [^\r\n]*" );

        static Dictionary<string, string> CaptureReleaseSettings()
        {
            return new[] { PlayerSettingsPath, ShipyardSettingsPath }.Where( File.Exists )
                .ToDictionary( path => path, File.ReadAllText );
        }

        static void RecordBuild( Build build, (string hash, bool dirty) source, Dictionary<string, string> settings )
        {
            var branch = RunGit( "symbolic-ref -q HEAD" );
            var publish = ShipyardMachine.instance.commitShipLog && branch.code == 0;
            var paths = new List<string>();
            var versionRecorded = false;
            var ancestor = RunGit( $"merge-base --is-ancestor {source.hash} HEAD" );
            var advanced = RunGit( $"diff --name-only {source.hash} HEAD" );
            // AfterBuild can commit the obfuscation map before the build record is written.
            var sameSource = ancestor.code == 0 && advanced.code == 0 &&
                ( advanced.output.Length == 0 || advanced.output == "ProjectSettings/ObfuscatorMapping.json" );

            foreach( var entry in settings )
            {
                var head = RunGit( $"show HEAD:{entry.Key}" );
                var unchanged = File.Exists( entry.Key ) && File.ReadAllText( entry.Key ) == entry.Value;
                var working = entry.Value.Replace( "\r\n", "\n" ).Trim();
                var committed = head.output.Replace( "\r\n", "\n" );
                var player = entry.Key == PlayerSettingsPath;
                if( head.code == 0 && working == committed )
                {
                    if( player ) versionRecorded = VersionLine.Match( committed ).Value == $"  bundleVersion: {build.Version}";
                    continue;
                }

                // PlayerSettings also stores unrelated settings. Only include it when the build changed its version alone.
                if( !publish || !sameSource || !unchanged ) continue;
                if( player && ( head.code != 0 || VersionLine.Match( working ).Value != $"  bundleVersion: {build.Version}" ||
                    VersionLine.Replace( working, "" ) != VersionLine.Replace( committed, "" ) ) ) continue;
                paths.Add( entry.Key );
                if( player ) versionRecorded = true;
            }

            var tag = "";
            if( ShipyardMachine.instance.tagBuilds && source.hash != "nogit" && versionRecorded && sameSource )
                tag = BuildTag( build );
            else if( ShipyardMachine.instance.tagBuilds && source.hash != "nogit" )
                Debug.LogWarning( "🏷️ Build tag skipped because the built version could not be recorded in Git. Check the pending Player Settings changes." );

            var file = WriteRecord( "build", build, null, null, tag );
            if( publish )
            {
                paths.Insert( 0, file );
                if( !CommitFiles( paths, $"Log build of build {build.Version} {build.Code} 📜" ) ) return;
            }

            var tagCommit = publish && sameSource ? Git().hash : source.hash;
            var tagged = tag.Length > 0 && Tag( build, tag, tagCommit, source.dirty );
            if( !publish ) return;
            if( tagged )
            {
                var pushed = RunGit( $"push --atomic origin \"HEAD:{branch.output}\" \"refs/tags/{tag}\"" );
                if( pushed.code != 0 ) Debug.LogWarning( $"🏷️ Build commit and tag {tag} were not pushed: {pushed.output}" );
            }
            else if( tag.Length == 0 ) PushCommit( file );
        }

        public static void Record( string kind, Build build, string steamBuildId = null, string fromPath = null )
        {
            var file = WriteRecord( kind, build, steamBuildId, fromPath, null );
            if( batchFiles != null ) batchFiles.Add( file );
            else CommitAlone( file, $"Log {kind} of build {build.Version} {build.Code} 📜" );
        }

        static List<string> batchFiles;

        /// <summary>
        /// While it lasts, the records written (an action on many builds) wait, and are committed and pushed together
        /// when it ends: one commit instead of one per build.
        /// </summary>
        public static IDisposable RecordBatch( string message ) => new Batch( message );

        sealed class Batch : IDisposable
        {
            readonly string message;
            readonly bool outer;
            public Batch( string message )
            {
                this.message = message;
                outer = batchFiles == null;
                if( outer ) batchFiles = new List<string>();
            }
            public void Dispose()
            {
                if( !outer ) return;
                var files = batchFiles;
                batchFiles = null;
                if( files.Count == 0 || !ShipyardMachine.instance.commitShipLog || RunGit( "symbolic-ref -q HEAD" ).code != 0 ) return;
                if( CommitFiles( files, message ) ) PushCommit( message );
            }
        }

        static string WriteRecord( string kind, Build build, string steamBuildId, string fromPath, string tag )
        {
            var now = DateTime.UtcNow;
            var info = Path.Combine( build.folder, "build_info.txt" );
            var lines = File.Exists( info ) ? File.ReadAllLines( info ) : new string[0];
            var record = new ShipRecord
            {
                kind = kind,
                utc = now.ToString( "yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture ),
                version = build.Version,
                code = build.Code,
                description = build.description,
                commit = lines.Length > 1 ? lines[1].Replace( "commit ", "" ) : "",
                dirty = Regex.IsMatch( build.Code, @"-DT\d+$" ),
                tags = build.tags?.ToArray() ?? new string[0],
                machine = Environment.MachineName,
                path = build.folder.Replace( '\\', '/' ),
                fromPath = fromPath?.Replace( '\\', '/' ),
                sizeMB = FolderBytes( build.folder ) / 1048576,
            };
            if( kind == "upload" )
            {
                record.appId = ShipyardProject.instance.appId;
                record.depotId = ShipyardProject.instance.depotId;
                record.branch = ShipyardProject.instance.branch?.Trim() ?? "";
                record.steamBuildId = steamBuildId ?? "";
            }
            var tagLine = lines.FirstOrDefault( l => l.StartsWith( "tag " ) );
            record.gitTag = tag ?? ( tagLine != null ? tagLine.Substring( 4 ) : "" );
            record.metrics = ReadMetrics( lines ).ToArray();
            var diff = kind == "build" ? ShipDiff.Load( build.folder ) : null;
            if( diff != null ) { record.diffFrom = diff.fromCode; record.diffBytes = diff.changedBytes; record.diffFiles = diff.changes.Count; }
            Directory.CreateDirectory( LOG_FOLDER );
            var file = Path.Combine( LOG_FOLDER, $"{now:yyyyMMdd-HHmmss}Z_{build.Code}_{kind}.json" ).Replace( '\\', '/' );
            File.WriteAllText( file, JsonUtility.ToJson( record, true ) );
            cachedRecords = null;
            Debug.Log( $"📜 {kind.Paint( ShipText.NAME )} of {build.Name.Paint( ShipText.NAME )} recorded in {file.Paint( ShipText.GRAY )}" );

            return file;
        }

        /// <summary>Commits and pushes one file without including other staged changes.</summary>
        public static void CommitAlone( string file, string message )
        {
            if( !ShipyardMachine.instance.commitShipLog || RunGit( "symbolic-ref -q HEAD" ).code != 0 ) return;
            if( CommitFiles( new[] { file }, message ) ) PushCommit( file );
        }

        static bool CommitFiles( IEnumerable<string> files, string message )
        {
            var paths = string.Join( " ", files.Select( file => $"\"{file}\"" ) );
            var added = RunGit( $"add -- {paths}" );
            var committed = added.code == 0 ? RunGit( $"commit -m \"{message}\" -- {paths}" ) : added;
            if( committed.code == 0 ) return true;
            Debug.LogWarning( $"?? Git could not commit {paths}: {committed.output}" );
            return false;
        }

        static void PushCommit( string file )
        {
            var pushed = RunGit( "push" );
            if( pushed.code != 0 ) Debug.LogWarning( $"?? {file} was not pushed: {pushed.output}" );
        }

        static List<ShipRecord> cachedRecords;

        /// <summary>Every ShipLog record, newest first.</summary>
        public static List<ShipRecord> Records()
        {
            if( cachedRecords != null ) return cachedRecords;
            cachedRecords = new List<ShipRecord>();
            if( Directory.Exists( LOG_FOLDER ) )
                foreach( var file in Directory.GetFiles( LOG_FOLDER, "*.json" ) )
                {
                    try { cachedRecords.Add( JsonUtility.FromJson<ShipRecord>( File.ReadAllText( file ) ) ); }
                    catch( Exception ) { }
                }
            cachedRecords.Sort( ( a, b ) => string.CompareOrdinal( b.utc, a.utc ) );
            return cachedRecords;
        }

        public static List<ShipRecord> Uploads() => Records().Where( r => r.kind == "upload" ).ToList();

        public static void ForgetRecords() => cachedRecords = null;

        // ---------- the builds on this machine ----------

        /// <summary>A build folder (one with build_info.txt) read back.</summary>
        public static Build? FromFolder( string folder )
        {
            if( string.IsNullOrEmpty( folder ) ) return null;
            folder = Path.GetFullPath( folder );
            var legacy = Directory.Exists( Path.Combine( folder, LEGACY_SHIP_FOLDER ) );
            var ship = Path.Combine( folder, legacy ? LEGACY_SHIP_FOLDER : SHIP_FOLDER );
            if( !Directory.Exists( ship ) ) return null;
            var info = Path.Combine( folder, "build_info.txt" );
            var lines = File.Exists( info ) ? File.ReadAllLines( info ) : new string[0];
            // a build that failed, or whose ship check failed, is not listed (legacy ones never got a ship/ then)
            if( !legacy && ( lines.Any( l => l.StartsWith( "result " ) && !l.StartsWith( "result Succeeded" ) ) || lines.Any( l => l.StartsWith( CHECK_FAILED ) ) ) ) return null;
            var tagLine = lines.FirstOrDefault( l => l.StartsWith( "tags " ) );
            var parked = ParkedDebugPath( folder );
            return new Build
            {
                folder = folder,
                ship = ship,
                debug = Path.Combine( folder, legacy ? SHIP_FOLDER : DEBUG_FOLDER ),
                parked = parked != null && Directory.Exists( parked ) ? parked : null,
                legacy = legacy,
                description = lines.Length > 0 ? lines[0] : Path.GetFileName( folder ),
                tags = tagLine != null ? tagLine.Substring( 5 ).Split( new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries ).ToList()
                    : lines.Contains( "obfuscated" ) ? new List<string> { "obf" } : new List<string>(),
                metrics = ReadMetrics( lines ),
            };
        }

        // "metric total 812.3 s" lines of build_info.txt
        static List<ShipMetric> ReadMetrics( IEnumerable<string> lines )
        {
            var metrics = new List<ShipMetric>();
            foreach( var line in lines.Where( l => l.StartsWith( "metric " ) ) )
            {
                var parts = line.Split( new[] { ' ' }, 4 );
                if( parts.Length >= 3 && double.TryParse( parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value ) )
                    metrics.Add( new ShipMetric( parts[1].Replace( '_', ' ' ), value, parts.Length > 3 ? parts[3] : "" ) );
            }
            return metrics;
        }

        /// <summary>
        /// Every build on this machine: those in the output and backup folders, and those the ShipLog places here (made
        /// by another clone, or moved), newest first.
        /// </summary>
        public static List<Build> BuildsHere()
        {
            var machine = ShipyardMachine.instance;
            var folders = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
            foreach( var root in new[] { machine.outputRoot, ShipyardGlobal.BackupRoot } )
                if( !string.IsNullOrWhiteSpace( root ) && Directory.Exists( root ) )
                    foreach( var folder in Directory.GetDirectories( root ) )
                        // a move that did not finish leaves "{name}.partial": not a build until ShipTransfer completes it
                        if( !folder.EndsWith( ".partial", StringComparison.OrdinalIgnoreCase ) && File.Exists( Path.Combine( folder, "build_info.txt" ) ) ) folders.Add( Path.GetFullPath( folder ) );
            foreach( var record in Records().Where( r => r.OnThisMachine && ( r.kind == "build" || r.kind == "move" ) && !string.IsNullOrEmpty( r.path ) ) )
                if( Directory.Exists( record.path ) ) folders.Add( Path.GetFullPath( record.path ) );
            return folders.Select( FromFolder ).Where( b => b != null ).Select( b => b.Value )
                .OrderByDescending( Age, StringComparer.Ordinal ).ToList();
        }

        /// <summary>
        /// Sorts builds by when they were made: the hour in the build's code (yyMMddHH), which a move keeps, unlike the
        /// folder's creation time (a move to another drive copies the folder); the folder's time only settles two builds
        /// of the same hour, and stands in for a folder without a code.
        /// </summary>
        public static string Age( Build build )
        {
            DateTime created;
            try { created = Directory.GetCreationTime( build.folder ); } catch( Exception ) { created = DateTime.MinValue; }
            var code = build.Code;
            var hour = code.Length >= 8 && code.Take( 8 ).All( char.IsDigit ) ? code.Substring( 0, 8 ) : created.ToString( "yyMMddHH" );
            return $"{hour}|{created:yyyyMMddHHmmss}";
        }

        /// <summary>Moves a build folder under another root, never losing a file (ShipTransfer), and records it.</summary>
        public static bool Move( Build build, string root )
        {
            if( !ShipTransfer.Move( build.folder, root, out var target ) ) return false;
            Moved( build.folder, target );
            return true;
        }

        /// <summary>Records a finished move (also one resumed after a crash).</summary>
        public static void Moved( string from, string to )
        {
            var moved = FromFolder( to );
            if( moved == null ) return;
            var machine = ShipyardMachine.instance;
            if( string.Equals( machine.lastShipFolder, from, StringComparison.OrdinalIgnoreCase ) ) { machine.lastShipFolder = to; machine.Save(); }
            Record( "move", moved.Value, fromPath: from );
        }

        /// <summary>Deletes a build folder for good, and records it.</summary>
        public static bool Delete( Build build )
        {
            var sizeMB = ( FolderBytes( build.folder ) + FolderBytes( build.parked ) ) / 1048576;
            try
            {
                Directory.Delete( ShipTransfer.Long( build.folder ), true );
                if( build.parked != null && Directory.Exists( build.parked ) ) Directory.Delete( ShipTransfer.Long( build.parked ), true );
            }
            catch( Exception e )
            {
                Debug.LogError( $"🗑️ Could not delete {build.Name}: {e.Message}" );
                return false;
            }
            Record( "delete", build );
            Debug.Log( $"🗑️ Deleted {build.Name.Paint( ShipText.NAME )}: {sizeMB.ToString().Paint( ShipText.NUMBER )} MB freed" );
            return true;
        }

        public static long FolderBytes( string folder ) =>
            !string.IsNullOrEmpty( folder ) && Directory.Exists( folder ) ? Directory.GetFiles( folder, "*", SearchOption.AllDirectories ).Sum( f => new FileInfo( f ).Length ) : 0;

        // ---------- what does not ship ----------

        /// <summary>Where a build's debug folder waits under the backup root (null: no backup root).</summary>
        static string ParkedDebugPath( string folder )
        {
            var backup = ShipyardGlobal.BackupRoot;
            if( string.IsNullOrWhiteSpace( backup ) ) return null;
            return Path.GetFullPath( Path.Combine( backup, PARKED_DEBUG_ROOT, Path.GetFileName( folder ) + "_debug" ) );
        }

        /// <summary>
        /// Turns a build made before debug/ into the current layout: Unity's do-not-ship files go to debug/, the rest
        /// of its output (a copy of ship/) is deleted, and ship/ becomes build/. Returns the build as it is now.
        /// </summary>
        public static Build? Slim( Build build )
        {
            if( !build.legacy ) return build;
            var raw = Path.Combine( build.folder, SHIP_FOLDER );
            var debug = Path.Combine( build.folder, DEBUG_FOLDER );
            var before = FolderBytes( build.folder );
            try
            {
                if( Directory.Exists( raw ) )
                {
                    SetAside( raw, debug );
                    // what is left was copied into ship/: anything else is kept, never deleted
                    var extra = Directory.GetFiles( raw, "*", SearchOption.AllDirectories )
                        .Where( f => { var copy = Path.Combine( build.ship, f.Substring( raw.Length + 1 ) ); return !File.Exists( copy ) || new FileInfo( copy ).Length != new FileInfo( f ).Length; } )
                        .ToList();
                    if( extra.Count > 0 )
                    {
                        Debug.LogError( $"🧹 {build.Name} not slimmed: {extra.Count} file(s) of its build are not in ship/ ({string.Join( ", ", extra.Take( 3 ).Select( Path.GetFileName ) )}). Nothing was deleted; debug/ holds what does not ship." );
                        return FromFolder( build.folder );
                    }
                    Directory.Delete( ShipTransfer.Long( raw ), true );
                }
                Directory.Move( build.ship, raw );
            }
            catch( Exception e )
            {
                Debug.LogError( $"🧹 Could not slim {build.Name}: {e.Message}" );
                return FromFolder( build.folder );
            }
            Debug.Log( $"🧹 Slimmed {build.Name.Paint( ShipText.NAME )}: {( ( before - FolderBytes( build.folder ) ) / 1048576 ).ToString().Paint( ShipText.NUMBER )} MB freed, debug kept in {debug.Paint( ShipText.GRAY )}" );
            return FromFolder( build.folder );
        }

        /// <summary>Deletes what a build keeps but does not ship (beside it or on the backup), and records it.</summary>
        public static bool DeleteDebug( Build build )
        {
            var slim = Slim( build );
            if( slim == null || slim.Value.legacy ) return false;
            build = slim.Value;
            var sizeMB = ( FolderBytes( build.debug ) + FolderBytes( build.parked ) ) / 1048576;
            try
            {
                if( Directory.Exists( build.debug ) ) Directory.Delete( ShipTransfer.Long( build.debug ), true );
                if( build.parked != null && Directory.Exists( build.parked ) ) Directory.Delete( ShipTransfer.Long( build.parked ), true );
            }
            catch( Exception e )
            {
                Debug.LogError( $"🗑️ Could not delete the debug files of {build.Name}: {e.Message}" );
                return false;
            }
            Record( "strip", build );
            Debug.Log( $"🗑️ Debug files of {build.Name.Paint( ShipText.NAME )} deleted: {sizeMB.ToString().Paint( ShipText.NUMBER )} MB freed" );
            return true;
        }

        /// <summary>Moves a build's debug folder to the backup root (ShipDebug/), with the same care as a build move.</summary>
        public static bool ParkDebug( Build build )
        {
            var slim = Slim( build );
            if( slim == null || slim.Value.legacy ) return false;
            build = slim.Value;
            var parked = ParkedDebugPath( build.folder );
            if( parked == null || !Directory.Exists( build.debug ) ) return false;
            if( !ShipTransfer.Move( build.debug, Path.GetDirectoryName( parked ), out var target, Path.GetFileName( parked ) ) ) return false;
            Debug.Log( $"🗄️ Debug files of {build.Name.Paint( ShipText.NAME )} moved to {target.Paint( ShipText.GRAY )}" );
            return true;
        }

        /// <summary>Brings a build's debug folder back from the backup root.</summary>
        public static bool RestoreDebug( Build build )
        {
            if( build.parked == null || Directory.Exists( build.debug ) ) return false;
            if( !ShipTransfer.Move( build.parked, build.folder, out var target, DEBUG_FOLDER ) ) return false;
            Debug.Log( $"↩️ Debug files of {build.Name.Paint( ShipText.NAME )} back in {target.Paint( ShipText.GRAY )}" );
            return true;
        }

        // ---------- play ----------

        /// <summary>
        /// Starts the game from a build's ship folder. Outside Steam, Steamworks finds the app by the SteamAppId
        /// variable given to the process: nothing is written into the build.
        /// </summary>
        public static void Play( Build build )
        {
            var exe = Path.Combine( build.ship, ShipyardProject.instance.Exe );
            if( !File.Exists( exe ) )
                exe = Directory.Exists( build.ship ) ? Directory.GetFiles( build.ship, "*.exe" ).FirstOrDefault( f => !Path.GetFileName( f ).StartsWith( "UnityCrashHandler", StringComparison.OrdinalIgnoreCase ) ) : null;
            if( exe == null ) { Debug.LogError( $"▶️ No game executable in {build.ship}" ); return; }
            var start = new ProcessStartInfo( exe ) { UseShellExecute = false, WorkingDirectory = build.ship };
            var appId = ShipyardProject.instance.appId;
            if( appId != 0 )
            {
                start.EnvironmentVariables["SteamAppId"] = appId.ToString();
                start.EnvironmentVariables["SteamGameId"] = appId.ToString();
            }
            try
            {
                using var game = Process.Start( start );
                Debug.Log( $"▶️ Playing {build.Name.Paint( ShipText.NAME )}{( appId != 0 ? $" (Steam AppID {appId.ToString().Paint( ShipText.NUMBER )})" : "" )}" );
            }
            catch( Exception e ) { Debug.LogError( $"▶️ Could not start {exe}: {e.Message}" ); }
        }

        // ---------- helpers ----------

        static string BuildTag( Build build )
        {
            var name = $"build/{build.Version}-{build.Code}";
            for( var suffix = 1; RunGit( $"show-ref --verify --quiet \"refs/tags/{name}\"" ).code == 0; suffix++ )
                name = $"build/{build.Version}-{build.Code}-{suffix}";
            return name;
        }

        static bool Tag( Build build, string name, string commit, bool dirty )
        {
            var message = $"{build.description} on {Environment.MachineName}{( dirty ? " (built with uncommitted changes)" : "" )}";
            var tagged = RunGit( $"tag -a \"{name}\" -m \"{message.Replace( "\"", "'" )}\" {commit}" );
            if( tagged.code != 0 ) { Debug.LogWarning( $"??? Could not tag {commit}: {tagged.output}" ); return false; }
            File.AppendAllText( Path.Combine( build.folder, "build_info.txt" ), $"tag {name}\n" );
            Debug.Log( $"??? Tagged {commit.Paint( ShipText.NUMBER )} as {name.Paint( ShipText.NAME )}" );
            return true;
        }

        /// <summary>The tracked files changed and not committed (what makes a build dirty), as git status lists them.</summary>
        public static List<string> DirtyFiles()
        {
            var status = RunGit( "status --porcelain --untracked-files=no" );
            return status.code == 0 ? status.output.Split( '\n' ).Select( l => l.TrimEnd( '\r' ) ).Where( l => l.Length > 0 && !l.StartsWith( "warning:" ) ).ToList() : new List<string>();
        }

        public static (string hash, bool dirty) Git()
        {
            var hash = RunGit( "rev-parse --short HEAD" );
            return ( hash.code == 0 && hash.output.Length > 0 ? hash.output : "nogit", DirtyFiles().Count > 0 );
        }

        static (int code, string output) RunGit( string args )
        {
            try
            {
                using var git = Process.Start( new ProcessStartInfo( "git", args ) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Directory.GetCurrentDirectory() } );
                var output = git.StandardOutput.ReadToEnd() + git.StandardError.ReadToEnd();
                git.WaitForExit();
                return ( git.ExitCode, output.Trim() );
            }
            catch( Exception e ) { return ( -1, e.Message ); }
        }

        static string Sanitize( string name ) => Regex.Replace( name, @"[^A-Za-z0-9]+", "" );

        public static string SizeText( string folder )
        {
            if( !Directory.Exists( folder ) ) return "?";
            var bytes = FolderBytes( folder );
            return bytes >= 1L << 30 ? $"{bytes / (float)( 1L << 30 ):N1} GB" : $"{bytes / 1048576f:N0} MB";
        }
    }
}
