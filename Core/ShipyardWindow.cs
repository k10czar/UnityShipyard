using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace K10.Shipyard
{
/// <summary>
/// K10 → 🚀 Shipyard: builds the active profile when asked (never on a commit), checks it, keeps what ships
/// apart and uploads it with steamcmd to a Steam branch. Shows every condition as a checklist, the version and the
/// next build code, every build on this machine (move to backup, delete), the uploads and the upload's progress.
/// Extensions (IShipyardExtension) add their options, checks and badges. See Shipyard and BuildStamp.
/// A window given a ShipyardMock shows the mock's made-up game instead, acts on nothing and saves nothing (the
/// README screenshot, ShipyardScreenshot).
/// </summary>
public sealed class ShipyardWindow : EditorWindow
{
    static readonly Color Green = new Color( .35f, .8f, .45f );
    static readonly Color Red = new Color( .95f, .4f, .35f );
    static readonly Color Amber = new Color( 1f, .75f, .3f );
    static readonly Color Blue = new Color( .45f, .7f, 1f );
    static readonly Color Gray = new Color( .6f, .6f, .6f );

    Vector2 scroll;
    List<ShipCheck> checks = new List<ShipCheck>();
    double checkedAt = -10;
    // made again after every script reload (a style kept from before would ignore a change to it)
    [System.NonSerialized] GUIStyle title, card, rich, hint, pill, big, sectionTitle, versionStyle, rightLabel, detail;

    /// <summary>A made-up game shown instead of this project (null: this project).</summary>
    [System.NonSerialized] public ShipyardMock mock;
    /// <summary>How tall the content was at the last repaint (to fit a screenshot to it).</summary>
    [System.NonSerialized] public float contentHeight;
    bool Live => mock == null;

    // this project's data, or the mock's
    string ProductName => Live ? Application.productName : mock.product;
    string Version => Live ? PlayerSettings.bundleVersion : mock.version;
    string MachineName => Live ? System.Environment.MachineName : mock.machine;
    string NextCode => Live ? BuildStamp.Preview() : mock.code;
    string SettingsFile => Live ? ShipyardGlobal.FilePath : mock.settingsFile;
    string BackupRoot => Live ? ShipyardGlobal.BackupRoot : mock.backupRoot;
    string LastShipFolder => Live ? ShipyardMachine.instance.lastShipFolder : mock.lastShipFolder;
    bool Uploading => Live ? Shipyard.Uploading : mock.uploading;
    float Progress => Live ? Shipyard.Progress : mock.progress;
    string Status => Live ? Shipyard.Status : mock.status;
    bool? LastUploadSucceeded => Live ? Shipyard.LastUploadSucceeded : null;
    string[] Tail => Live ? Shipyard.Tail : mock.tail;
    List<Shipyard.ShipRecord> Uploads() => Live ? Shipyard.Uploads() : mock.uploads;

    [MenuItem( "K10/🚀 Shipyard/🚀 Open", priority = 1 )]
    static void Open()
    {
        var window = GetWindow<ShipyardWindow>();
        window.titleContent = new GUIContent( "🚀 Shipyard" );
        window.minSize = new Vector2( 460, 520 );
    }

    void OnFocus() { checkedAt = -10; Shipyard.ForgetRecords(); builds = null; }
    void OnInspectorUpdate() { if( Uploading || EditorApplication.timeSinceStartup - checkedAt > 2 ) Repaint(); }

    void Styles()
    {
        if( title != null ) return;
        title = new GUIStyle( EditorStyles.boldLabel ) { fontSize = 18, richText = true };
        sectionTitle = new GUIStyle( EditorStyles.boldLabel ) { fontSize = 13, richText = true };
        card = new GUIStyle( EditorStyles.helpBox ) { padding = new RectOffset( 10, 10, 8, 10 ), margin = new RectOffset( 6, 6, 4, 6 ) };
        rich = new GUIStyle( EditorStyles.label ) { richText = true, wordWrap = true };
        hint = new GUIStyle( EditorStyles.miniLabel ) { richText = true, wordWrap = true, normal = { textColor = Gray } };
        pill = new GUIStyle( EditorStyles.miniButton ) { richText = true, fontStyle = FontStyle.Bold, fixedHeight = 18 };
        big = new GUIStyle( GUI.skin.button ) { fontSize = 13, fontStyle = FontStyle.Bold, fixedHeight = 34, richText = true };
    }

    static string Hex( Color c ) => ColorUtility.ToHtmlStringRGB( c );
    static string Paint( string text, Color c ) => $"<color=#{Hex( c )}>{text}</color>";

    void OnGUI()
    {
        // the mock is shown as an English page would show it (1.5 GB, not 1,5 GB)
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if( !Live ) System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { Draw(); }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    void Draw()
    {
        Styles();
        var fields = Live ? ShipyardFields.Read() : mock.fields;
        if( Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup - checkedAt > 2 )
        {
            checks = Live ? Shipyard.Checks() : mock.checks;
            checkedAt = EditorApplication.timeSinceStartup;
        }

        scroll = EditorGUILayout.BeginScrollView( scroll );
        EditorGUI.BeginChangeCheck();
        Header( fields );
        BuildCard( fields );
        ChecksCard();
        SteamCard( fields );
        if( EditorGUI.EndChangeCheck() && Live ) { fields.Write(); checkedAt = -10; }
        Actions();
        TransfersCard();
        UploadCard();
        BuildsCard( fields );
        UploadsCard();
        if( Event.current.type == EventType.Repaint ) contentHeight = GUILayoutUtility.GetLastRect().yMax;
        EditorGUILayout.EndScrollView();
    }

    // ---------- sections ----------

    // two columns: small details of the next build on the left; on the right, what is looked at most: the game,
    // its version (big) with the buttons that raise it, and the next build's code
    void Header( ShipyardFields fields )
    {
        versionStyle ??= new GUIStyle( EditorStyles.boldLabel ) { fontSize = 24, richText = true, fixedHeight = 32, alignment = TextAnchor.MiddleRight };
        rightLabel ??= new GUIStyle( rich ) { alignment = TextAnchor.MiddleRight, wordWrap = false };
        detail ??= new GUIStyle( hint ) { wordWrap = false };

        var code = NextCode;
        var parts = code.Split( '-' );
        var stamp = parts[0];
        var when = stamp.Length >= 8 ? $"{stamp.Substring( 4, 2 )}/{stamp.Substring( 2, 2 )}/{stamp.Substring( 0, 2 )} {stamp.Substring( 6, 2 )}h" : stamp;
        var who = stamp.Length > 8 ? stamp.Substring( 8 ) : "?";
        var commit = parts.Length > 1 ? parts[1] : "no git";
        var dirty = parts.Length > 2 ? parts[2] : null;

        EditorGUILayout.Space( 6 );
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 10 );
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Space( 4 );
                GUILayout.Label( $"🕒 {when}", detail );
                GUILayout.Label( $"💻 {who}  {Paint( MachineName, Gray )}", detail );
                GUILayout.Label( $"🔀 commit {commit}", detail );
                GUILayout.Label( dirty != null ? $"✏️ {Paint( $"{dirty.Substring( 2 )} uncommitted files", Amber )}" : Paint( "✅ clean", Green ), detail );
                GUILayout.Label( "ShipLog can commit a raised version with the next\nsuccessful build.", detail );
            }
            GUILayout.FlexibleSpace();
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Label( Paint( ProductName, Gray ), rightLabel );
                GUILayout.Label( $"🏷️ {Paint( Version, Amber )}", versionStyle );
                using( new EditorGUILayout.HorizontalScope() )
                {
                    GUILayout.FlexibleSpace();
                    // in the order of the version's numbers: major.minor.patch
                    if( GUILayout.Button( new GUIContent( "＋ major", "0.2.0 → 1.0.0" ), EditorStyles.miniButtonLeft, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 0 );
                    if( GUILayout.Button( new GUIContent( "＋ minor", "0.1.1 → 0.2.0" ), EditorStyles.miniButtonMid, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 1 );
                    if( GUILayout.Button( new GUIContent( "＋ patch", "0.1.0 → 0.1.1" ), EditorStyles.miniButtonRight, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 2 );
                }
                using( new EditorGUILayout.HorizontalScope() )
                {
                    GUILayout.FlexibleSpace();
                    var next = fields.raisePatch ? BuildStamp.Raised( Version, 2 ) : Version;
                    fields.raisePatch = GUILayout.Toggle( fields.raisePatch, new GUIContent( $" Raise patch · builds {next}", "Every Shipyard build raises the patch version first; a build that fails or is cancelled gives the number back. Unity's own Build button never raises it" ) );
                }
                GUILayout.Label( new GUIContent( Paint( code, Green ), "The code the next build gets: hour and computer, commit, uncommitted files" ), rightLabel );
            }
            GUILayout.Space( 10 );
        }
    }

    void BuildCard( ShipyardFields fields )
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( "🏗️ Build", sectionTitle );
            var profile = Live ? BuildProfile.GetActiveBuildProfile() : null;
            var profileName = Live ? profile?.name : mock.profile;
            var define = fields.uploadDefine?.Trim();
            var steam = Live ? profile != null && !string.IsNullOrEmpty( define ) && profile.scriptingDefines.Contains( define ) : mock.steamProfile;
            using( new EditorGUILayout.HorizontalScope() )
            {
                EditorGUILayout.PrefixLabel( "Profile" );
                var color = profileName == null ? Red : steam ? Green : Gray;
                GUILayout.Label( Paint( profileName != null ? $"{( steam ? "🎮" : "🪟" )} {profileName}" : "❌ none", color ), rich );
                if( GUILayout.Button( "Build Profiles…", EditorStyles.miniButton, GUILayout.Width( 100 ) ) && Live ) EditorApplication.ExecuteMenuItem( "File/Build Profiles" );
            }

            foreach( var extension in ShipyardExtensions.Active ) extension.DrawBuildOptions();

            using( new EditorGUILayout.HorizontalScope() )
            {
                fields.outputRoot = EditorGUILayout.TextField( new GUIContent( "📁 Output", "One folder per build, kept (relative to the project, or absolute)" ), fields.outputRoot );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && Live )
                {
                    var chosen = EditorUtility.OpenFolderPanel( "Builds go to", fields.outputRoot, "" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.outputRoot = chosen; GUI.changed = true; }
                }
            }
        }
    }

    void ChecksCard()
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            var build = checks.Where( c => !c.forUpload ).ToList();
            var upload = checks.Where( c => c.forUpload ).ToList();
            GUILayout.Label( $"✅ Checks  {Paint( $"{build.Count( c => c.ok )}/{build.Count} to build · {upload.Count( c => c.ok )}/{upload.Count} to upload", Gray )}", sectionTitle );
            foreach( var check in checks ) CheckRow( check );
        }
    }

    readonly HashSet<string> expanded = new HashSet<string>();
    [System.NonSerialized] GUIStyle chip, foldRow;

    // a failing check folds: click the row to see its fix and, for a list, every item as a chip that opens its script
    void CheckRow( ShipCheck check )
    {
        chip ??= new GUIStyle( EditorStyles.miniButton ) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, fixedHeight = 18 };
        foldRow ??= new GUIStyle( rich ) { wordWrap = false };
        var key = check.label.Split( ':' )[0];
        var hasList = check.items != null && check.items.Count > 0;
        var foldable = !check.ok && ( hasList || check.fix.Length > 70 );
        var open = !foldable || expanded.Contains( key );
        var icon = check.ok ? "✅" : check.forUpload ? "⚪" : "❌";
        var arrow = foldable ? ( open ? "▼ " : "▶ " ) : "";
        var tag = check.forUpload ? Paint( "  ☁️ upload", Gray ) : "";
        var label = check.ok ? check.label : Paint( check.label, check.forUpload ? Amber : Red );

        var row = GUILayoutUtility.GetRect( new GUIContent( "x" ), foldRow, GUILayout.ExpandWidth( true ) );
        GUI.Label( row, $"{Paint( arrow, Gray )}{icon} {label}{tag}", foldRow );
        if( foldable && Event.current.type == EventType.MouseDown && row.Contains( Event.current.mousePosition ) )
        {
            if( !expanded.Remove( key ) ) expanded.Add( key );
            Event.current.Use();
        }
        if( check.ok || !open ) return;

        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 22 );
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Label( check.fix, hint );
                if( !hasList ) return;
                const int SHOWN = 60;
                var columns = Mathf.Max( 1, (int)( ( position.width - 70 ) / 190 ) );
                var items = check.items.Take( SHOWN ).ToList();
                for( int i = 0; i < items.Count; i += columns )
                    using( new EditorGUILayout.HorizontalScope() )
                    {
                        for( int c = 0; c < columns; c++ )
                        {
                            if( i + c >= items.Count ) { GUILayout.FlexibleSpace(); continue; }
                            var full = items[i + c];
                            var shortName = full.Substring( full.LastIndexOf( '.' ) + 1 );
                            if( GUILayout.Button( new GUIContent( $"📄 {shortName}", $"{full}: click to open its script" ), chip, GUILayout.Width( 180 ) ) ) OpenScript( shortName );
                        }
                    }
                using( new EditorGUILayout.HorizontalScope() )
                {
                    if( check.items.Count > SHOWN ) GUILayout.Label( $"…and {check.items.Count - SHOWN} more", hint );
                    GUILayout.FlexibleSpace();
                    if( GUILayout.Button( $"📋 Copy all {check.items.Count}", EditorStyles.miniButton, GUILayout.Width( 110 ) ) )
                        EditorGUIUtility.systemCopyBuffer = string.Join( "\n", check.items );
                }
            }
        }
    }

    // the script that declares a class (a file of its name, else any script mentioning "class Name")
    static void OpenScript( string className )
    {
        var paths = AssetDatabase.FindAssets( $"t:MonoScript {className}" ).Select( AssetDatabase.GUIDToAssetPath ).ToList();
        var path = paths.FirstOrDefault( p => Path.GetFileNameWithoutExtension( p ) == className )
            ?? AssetDatabase.FindAssets( "t:MonoScript", new[] { "Assets/Codes" } ).Select( AssetDatabase.GUIDToAssetPath )
                .FirstOrDefault( p => File.ReadAllText( p ).Contains( $"class {className}" ) );
        if( path != null ) AssetDatabase.OpenAsset( AssetDatabase.LoadAssetAtPath<MonoScript>( path ) );
        else Debug.LogWarning( $"🔍 No script found for {className.Paint( ShipText.NAME )}" );
    }

    void SteamCard( ShipyardFields fields )
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( "☁️ Steam", sectionTitle );
            GUILayout.Label( "Shared settings are committed (ProjectSettings), this machine's are not (UserSettings).", hint );
            var app = EditorGUILayout.LongField( new GUIContent( "🎮 AppID", "Steamworks → App Admin (committed)" ), fields.appId );
            fields.appId = (uint)Mathf.Clamp( app, 0, uint.MaxValue );
            fields.exeName = EditorGUILayout.TextField( new GUIContent( "🪟 Executable name", $"Without .exe; empty: the product name without spaces ({( Live ? ShipyardProject.instance.Exe : fields.exeName + ".exe" )}) (committed)" ), fields.exeName );
            fields.uploadDefine = EditorGUILayout.TextField( new GUIContent( "🎮 Upload profile define", "A scripting define the active build profile must have to upload, e.g. the Steam profile's. Empty: none (committed)" ), fields.uploadDefine );
            var depot = EditorGUILayout.LongField( new GUIContent( "📦 Windows depot", "Steamworks → SteamPipe → Depots (committed)" ), fields.depotId );
            fields.depotId = (uint)Mathf.Clamp( depot, 0, uint.MaxValue );
            fields.branch = EditorGUILayout.TextField( new GUIContent( "🌿 Set live on branch", "Made in Steamworks first. Empty: uploaded, not set live. Never 'default' (committed)" ), fields.branch );
            if( string.IsNullOrWhiteSpace( fields.branch ) ) GUILayout.Label( "Uploaded builds will not be set live: pick it in Steamworks → Builds.", hint );

            EditorGUILayout.Space( 4 );
            GUILayout.Label( $"💻 This computer, every project ({SettingsFile})", EditorStyles.miniBoldLabel );
            fields.account = EditorGUILayout.TextField( new GUIContent( "👤 Steam account", "The account that uploads, for every project on this computer (%APPDATA%/K10/Ship.json). No password here: steamcmd keeps the login made in its terminal" ), fields.account );
            using( new EditorGUILayout.HorizontalScope() )
            {
                fields.steamCmd = EditorGUILayout.TextField( new GUIContent( "🛠️ steamcmd.exe", "Steamworks SDK: tools/ContentBuilder/builder/steamcmd.exe, for every project on this computer" ), fields.steamCmd );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && Live )
                {
                    var chosen = EditorUtility.OpenFilePanel( "steamcmd.exe", Path.GetDirectoryName( fields.steamCmd ?? "" ), "exe" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.steamCmd = chosen; GUI.changed = true; }
                }
            }
            using( new EditorGUILayout.HorizontalScope() )
            {
                if( GUILayout.Button( new GUIContent( "🔑 Log in to steamcmd (once)", "Opens a terminal: type the password and the Steam Guard code there. steamcmd keeps the login for the uploads" ), GUILayout.Height( 22 ) ) && Live )
                    Shipyard.LoginInTerminal();
                GUILayout.Label( "Password and Steam Guard are typed in the terminal, never here.", hint );
            }
            fields.tagBuilds = EditorGUILayout.ToggleLeft( new GUIContent( "🏷️ Tag each build's commit in git (build/<version>-<code>)", "An annotated tag on the commit the build came from, pushed with the ShipLog records" ), fields.tagBuilds );
            fields.commitShipLog = EditorGUILayout.ToggleLeft( new GUIContent( "📜 Commit and push ShipLog records", "Commits the build JSON with the version and shared Shipyard settings used by the build. Upload, move and delete records are committed separately." ), fields.commitShipLog );
        }
    }

    void Actions()
    {
        var canBuild = checks.All( c => c.ok || c.forUpload );
        var canUpload = checks.All( c => c.ok );
        using( new EditorGUI.DisabledScope( Uploading ) )
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 6 );
            var previous = GUI.backgroundColor;
            using( new EditorGUI.DisabledScope( !canBuild ) )
            {
                GUI.backgroundColor = Blue;
                if( GUILayout.Button( new GUIContent( "🏗️ Build", "Build, check and stage. Nothing is uploaded" ), big ) && Live ) Run( upload: false );
            }
            using( new EditorGUI.DisabledScope( !canUpload ) )
            {
                GUI.backgroundColor = Green;
                if( GUILayout.Button( new GUIContent( "🚀 Build & Upload", canUpload ? "Build, check, stage and upload to Steam" : "Fix the checks above first" ), big ) && Live ) Run( upload: true );
            }
            GUI.backgroundColor = previous;
            GUILayout.Space( 6 );
        }
        AutoUploadRow();
    }

    // the safety cover: armed, an upload goes without its prompt, until Unity closes or the target changes
    void AutoUploadRow()
    {
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 8 );
            if( Live && AutoUpload )
            {
                var branch = ShipyardProject.instance.branch?.Trim();
                var where = string.IsNullOrEmpty( branch ) ? "not set live" : $"live on '{branch}'";
                GUILayout.Label( $"🔓 {Paint( "Uploads without asking", Amber )}  {Paint( $"{ShipyardGlobal.Account} · {where} · until Unity closes", Gray )}", rich );
                var previous = GUI.backgroundColor;
                GUI.backgroundColor = Amber;
                if( GUILayout.Button( new GUIContent( "🔒 Ask again", "Put the cover back: every upload asks first" ), GUILayout.Width( 100 ) ) ) DisarmAutoUpload();
                GUI.backgroundColor = previous;
            }
            else
            {
                GUILayout.FlexibleSpace();
                if( GUILayout.Button( new GUIContent( "🛡️ Upload without asking…", "Lift the cover: uploads stop asking until Unity closes. Shows the risks first" ), EditorStyles.miniButton, GUILayout.Width( 170 ) ) && Live ) ArmAutoUpload();
            }
            GUILayout.Space( 8 );
        }
    }

    const string AUTO_UPLOAD_KEY = "K10.Shipyard.AutoUpload";

    // what the cover was lifted for: another account, app, depot or branch puts it back
    static string UploadTarget
    {
        get
        {
            var project = ShipyardProject.instance;
            return $"{ShipyardGlobal.Account}|{project.appId}|{project.depotId}|{project.branch?.Trim()}";
        }
    }

    static bool AutoUpload => SessionState.GetString( AUTO_UPLOAD_KEY, "" ) == UploadTarget;

    static void DisarmAutoUpload() => SessionState.EraseString( AUTO_UPLOAD_KEY );

    static void ArmAutoUpload()
    {
        var project = ShipyardProject.instance;
        var branch = project.branch?.Trim();
        var live = string.IsNullOrEmpty( branch )
            ? "Builds are uploaded but not set live: nobody gets them until you pick one in Steamworks."
            : $"Each upload goes live on the branch '{branch}' at once: everyone on that branch downloads it, a broken build included.";
        var message = $"🚀 Build & Upload and ☁️ Upload will send builds to Steam without asking:\n\n" +
            $"• account {ShipyardGlobal.Account}, app {project.appId}, depot {project.depotId}\n" +
            $"• {live}\n" +
            "• A build finished while you are away is uploaded without a last look.\n\n" +
            "It stays on until Unity closes, and turns off by itself if the account, app, depot or branch changes. A build an extension warns about (obfuscation off, for example) still asks.";
        if( EditorUtility.DisplayDialog( "Upload without asking?", message, "Upload without asking", "Keep asking" ) )
            SessionState.SetString( AUTO_UPLOAD_KEY, UploadTarget );
    }

    void UploadCard()
    {
        if( !Uploading && string.IsNullOrEmpty( Status ) ) return;
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            var state = Uploading ? Paint( "uploading…", Blue ) : LastUploadSucceeded == true ? Paint( "done", Green ) : Paint( "stopped", Red );
            GUILayout.Label( $"☁️ Upload  {state}", sectionTitle );
            if( Uploading )
            {
                var rect = GUILayoutUtility.GetRect( 18, 18, GUILayout.ExpandWidth( true ) );
                EditorGUI.ProgressBar( rect, Progress, $"{Progress:P0}" );
            }
            GUILayout.Label( Status, rich );
            foreach( var line in Tail ) GUILayout.Label( line, hint );
            if( Uploading && GUILayout.Button( "✖ Cancel upload", GUILayout.Width( 130 ) ) && Live ) Shipyard.CancelUpload();
        }
    }

    List<Shipyard.Build> builds;
    readonly Dictionary<string, long> sizes = new Dictionary<string, long>();

    void ScanBuilds()
    {
        sizes.Clear();
        if( !Live )
        {
            builds = mock.builds;
            foreach( var pair in mock.sizes ) sizes[pair.Key] = pair.Value;
            return;
        }
        builds = Shipyard.BuildsHere();
        foreach( var build in builds ) sizes[build.folder] = Shipyard.FolderBytes( build.folder );
    }

    static string MB( long bytes ) => bytes >= 1L << 30 ? $"{bytes / (float)( 1L << 30 ):N1} GB" : $"{bytes / 1048576f:N0} MB";

    // every build on this machine: where it is, its size, whether it went up; open, upload, move to backup, delete
    void BuildsCard( ShipyardFields fields )
    {
        if( builds == null ) ScanBuilds();
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                GUILayout.Label( $"🗂️ Builds  {Paint( $"{builds.Count} on this machine · {MB( sizes.Values.Sum() )}", Gray )}", sectionTitle );
                GUILayout.FlexibleSpace();
                if( GUILayout.Button( new GUIContent( "🔄", "Scan again" ), EditorStyles.miniButton, GUILayout.Width( 28 ) ) ) ScanBuilds();
            }
            using( new EditorGUILayout.HorizontalScope() )
            {
                EditorGUI.BeginChangeCheck();
                fields.backupBase = EditorGUILayout.TextField( new GUIContent( "🗄️ Backup base folder", $"Old builds of every game go here, each in its own subfolder (this one: {BackupRoot}). For every project on this computer; empty: Builds/Backup in the project" ), fields.backupBase );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && Live )
                {
                    var chosen = EditorUtility.OpenFolderPanel( "Backup builds of every game to", fields.backupBase, "" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.backupBase = chosen; GUI.changed = true; }
                }
                if( EditorGUI.EndChangeCheck() && Live ) { fields.Write(); ScanBuilds(); }
            }
            if( builds.Count == 0 ) { GUILayout.Label( "No build yet on this machine.", hint ); return; }

            var uploads = Uploads();
            var backup = Path.GetFullPath( BackupRoot );
            foreach( var build in builds.ToList() )
            {
                var last = string.Equals( build.folder, LastShipFolder, System.StringComparison.OrdinalIgnoreCase );
                var onBackup = backup != null && build.folder.StartsWith( backup, System.StringComparison.OrdinalIgnoreCase );
                var upload = uploads.FirstOrDefault( r => r.code == build.Code && r.version == build.Version );
                using( new EditorGUILayout.VerticalScope( EditorStyles.helpBox ) )
                {
                    var mode = Badges( build.tags );
                    var place = onBackup ? Paint( "🗄️ backup", Blue ) : Paint( $"💾 {Path.GetPathRoot( build.folder )}", Gray );
                    var star = last ? Paint( "  ★ last", Amber ) : "";
                    sizes.TryGetValue( build.folder, out var bytes );
                    GUILayout.Label( $"{mode} {Paint( build.Version, Amber )} · {Paint( build.Code, Green )}  {Paint( MB( bytes ), Gray )}  {place}{star}", rich );
                    GUILayout.Label( upload != null
                        ? Paint( $"☁️ uploaded {upload.Local:dd/MM HH:mm}{( string.IsNullOrEmpty( upload.branch ) ? "" : $" · {upload.branch}" )} · #{upload.steamBuildId}", Green )
                        : $"{Paint( "not uploaded", Gray )} {Paint( "· " + build.description, Gray )}", hint );
                    // how long it took, Addressables included, and where the time went
                    var total = build.Metric( "total" );
                    if( total != null )
                    {
                        var partsOf = build.metrics.Where( m => m.name != "total" ).Select( m => $"{m.name} {m}" );
                        GUILayout.Label( $"⏱️ {Paint( total.ToString(), Blue )}  {Paint( string.Join( " · ", partsOf ), Gray )}", hint );
                    }
                    using( new EditorGUILayout.HorizontalScope() )
                    {
                        if( GUILayout.Button( new GUIContent( "📂", build.folder ), EditorStyles.miniButtonLeft, GUILayout.Width( 30 ) ) && Live ) EditorUtility.RevealInFinder( build.ship );
                        using( new EditorGUI.DisabledScope( Uploading ) )
                            if( GUILayout.Button( new GUIContent( "☁️ Upload", $"Upload {build.Name} to Steam" ), EditorStyles.miniButtonMid ) && Live && Confirm( build ) ) Shipyard.Upload( build );
                        using( new EditorGUI.DisabledScope( backup == null || onBackup ) )
                            if( GUILayout.Button( new GUIContent( "🗄️ To backup", backup == null ? "Set a backup folder first" : $"Move to {backup}" ), EditorStyles.miniButtonMid ) && Live
                                && EditorUtility.DisplayDialog( "Move build", $"Move {build.Name} ({MB( bytes )}) to {backup}?", "Move", "Cancel" ) )
                            { Shipyard.Move( build, backup ); ScanBuilds(); GUIUtility.ExitGUI(); }
                        var previous = GUI.backgroundColor;
                        GUI.backgroundColor = Red;
                        if( GUILayout.Button( new GUIContent( "🗑️", "Delete this build for good" ), EditorStyles.miniButtonRight, GUILayout.Width( 30 ) ) && Live
                            && EditorUtility.DisplayDialog( "Delete build", $"Delete {build.Name} ({MB( bytes )}) for good?\n\n{build.folder}{( upload != null ? "\n\nIt was uploaded: its debug symbols and name map go with it." : "" )}", "Delete", "Cancel" ) )
                        { Shipyard.Delete( build ); ScanBuilds(); GUIUtility.ExitGUI(); }
                        GUI.backgroundColor = previous;
                    }
                }
            }
        }
    }

    void UploadsCard()
    {
        var records = Uploads();
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( $"📜 Uploads  {Paint( $"{records.Count} recorded in {Shipyard.LOG_FOLDER}/ · local time", Gray )}", sectionTitle );
            if( records.Count == 0 ) { GUILayout.Label( "Nothing uploaded yet.", hint ); return; }
            foreach( var record in records.Take( 8 ) )
            {
                var mode = Badges( record.tags );
                var branch = string.IsNullOrEmpty( record.branch ) ? Paint( "not live", Gray ) : Paint( record.branch, Blue );
                GUILayout.Label( $"{mode} {Paint( record.Local.ToString( "dd/MM HH:mm" ), Gray )}  {Paint( record.version, Amber )} · {Paint( record.code, Green )}  {branch}  {Paint( $"#{record.steamBuildId} {record.commit}{( record.dirty ? " dirty" : "" )} · {record.machine}", Gray )}", rich );
            }
        }
    }

    // the badges the extensions give these tags (🔒 obfuscated, ⚡ plain...)
    static string Badges( IReadOnlyCollection<string> tags )
    {
        tags ??= new string[0];
        var badges = ShipyardExtensions.Active.Select( e => e.Badge( tags ) ).Where( b => !string.IsNullOrEmpty( b ) ).ToList();
        return badges.Count > 0 ? string.Join( " ", badges ) : "📦";
    }

    // a move between drives that did not finish (a crash, a cancel): resume it
    void TransfersCard()
    {
        if( !Live ) return;
        var pending = ShipTransfer.Pending().ToList();
        if( pending.Count == 0 ) return;
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( $"🗄️ {Paint( "Unfinished build move", Amber )}", sectionTitle );
            foreach( var line in pending ) GUILayout.Label( line, hint );
            GUILayout.Label( "Nothing is lost: the source is deleted only after the copy is complete and every file's SHA-256 matches.", hint );
            if( GUILayout.Button( "▶ Resume", GUILayout.Width( 120 ) ) ) { ShipTransfer.ResumeAll(); builds = null; GUIUtility.ExitGUI(); }
        }
    }

    // ---------- run ----------

    static void Run( bool upload )
    {
        var machine = ShipyardMachine.instance;
        var problems = Shipyard.Problems( upload );
        if( problems.Count > 0 ) { EditorUtility.DisplayDialog( "Ship", string.Join( "\n\n", problems ), "OK" ); return; }
        var git = Shipyard.Git();
        var dirty = git.dirty ? Shipyard.DirtyFiles() : new List<string>();
        if( dirty.Count > 0 && !EditorUtility.DisplayDialog( "Ship: uncommitted changes",
            $"These tracked files differ from commit {git.hash}, so the build would hold something no commit describes (its code, folder and tag end in -DT{dirty.Count}):\n\n{string.Join( "\n", dirty.Take( 15 ) )}{( dirty.Count > 15 ? $"\n…and {dirty.Count - 15} more" : "" )}\n\nUnity often rewrites settings and .meta files by itself on import: commit them (or discard them) for a clean build.",
            "Build anyway", "Cancel" ) ) return;
        var build = Shipyard.BuildPlayer();
        foreach( var window in Resources.FindObjectsOfTypeAll<ShipyardWindow>() ) window.builds = null;
        if( build == null ) { EditorUtility.DisplayDialog( "Ship", "The build or its check failed: see the Console.", "OK" ); return; }
        if( upload && Confirm( build.Value ) ) Shipyard.Upload( build.Value );
    }

    static bool Confirm( Shipyard.Build build )
    {
        var branch = ShipyardProject.instance.branch?.Trim();
        var live = string.IsNullOrEmpty( branch ) ? "It will not be set live on any branch." : $"It goes live on the branch '{branch}'.";
        var warnings = string.Concat( ShipyardExtensions.Active.Select( e => e.UploadWarning( build.tags ?? new List<string>() ) ).Where( w => !string.IsNullOrEmpty( w ) ).Select( w => "\n\n" + w ) );
        // armed: no prompt, unless an extension has something to say about this build
        if( AutoUpload && warnings.Length == 0 )
        {
            Debug.Log( $"🔓 Uploading {build.Name.Paint( ShipText.NAME )} without asking (armed until Unity closes)" );
            return true;
        }
        var armed = AutoUpload ? "\n\nUploads are set to go without asking, but this build has warnings." : "";
        return EditorUtility.DisplayDialog( "Upload to Steam", $"Upload {build.Name} ({build.description}) with the account {ShipyardGlobal.Account}?\n\n{live}{warnings}{armed}", "Upload", "Cancel" );
    }
}
}
