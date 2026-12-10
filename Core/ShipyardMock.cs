using System;
using System.Collections.Generic;
using System.Linq;

namespace K10.Shipyard
{
    /// <summary>
    /// A made-up game for the README screenshot (K10 → 🚀 Shipyard → 📸 README screenshot): its settings, checks,
    /// builds, uploads and an upload in progress. Nothing is read from this project, this clone or this computer (no
    /// names, paths or accounts), and a window showing it writes nothing back.
    /// </summary>
    public sealed class ShipyardMock
    {
        public string product = "Unity Game";
        public string version = "1.4.2";
        public string machine = "BUILD-PC";
        public string code;
        public string profile = "Steam Windows";
        public bool steamProfile = true;
        public string settingsFile = "%APPDATA%/K10/Shipyard.json";
        public string backupRoot = "E:/GameBuilds/Backup/Unity Game";
        public string lastShipFolder;
        public ShipyardFields fields;
        public List<ShipCheck> checks;
        public List<Shipyard.Build> builds;
        public Dictionary<string, long> sizes = new Dictionary<string, long>();
        public Dictionary<string, long> debugSizes = new Dictionary<string, long>();
        public List<Shipyard.ShipRecord> uploads;
        public Dictionary<string, ShipDiff.Report> diffs = new Dictionary<string, ShipDiff.Report>();
        public bool uploading = true;
        public float progress = .64f;
        public string status;
        public string[] tail;

        const string OUTPUT = "D:/Dev/UnityGame/Builds/Ship";
        const long MB = 1048576;

        public static ShipyardMock Make()
        {
            var mock = new ShipyardMock();
            var now = DateTime.Now;
            string Code( double hoursAgo, string commit ) => $"{now.AddHours( -hoursAgo ):yyMMddHH}BU-{commit}";
            mock.code = Code( 0, "7f3" );

            mock.fields = new ShipyardFields
            {
                appId = 480,
                depotId = 481,
                exeName = "UnityGame",
                uploadDefine = "STEAM_BUILD",
                branch = "beta",
                account = "studio_builds",
                steamCmd = "C:/SteamworksSDK/tools/ContentBuilder/builder/steamcmd.exe",
                backupBase = "E:/GameBuilds/Backup",
                outputRoot = "Builds/Ship",
                tagBuilds = true,
                commitShipLog = true,
                raisePatch = true,
            };

            ShipCheck Check( string label, bool forUpload = false ) => new ShipCheck { label = label, ok = true, fix = "", forUpload = forUpload };
            mock.checks = new List<ShipCheck>
            {
                Check( "Editor idle" ),
                Check( "Windows x64 profile" ),
                Check( "IL2CPP" ),
                Check( "Release build" ),
                Check( "Names kept for [SerializeReference]" ),
                Check( "[SerializeReference] fields keep their names" ),
                Check( "Upload profile (STEAM_BUILD)", true ),
                Check( "Steam AppID", true ),
                Check( "Windows depot", true ),
                Check( "steamcmd.exe", true ),
                Check( "Steam account", true ),
                Check( "Branch is not default", true ),
            };

            // newest first, as the window lists them: the one going up now, two of the last version, an old one on backup
            mock.builds = new List<Shipyard.Build>();
            void Build( string root, string version, string code, string tag, long megabytes, long debugMegabytes, params ShipMetric[] metrics )
            {
                var folder = System.IO.Path.GetFullPath( $"{root}/{code}_{mock.profile}_{tag}" );
                mock.debugSizes[folder] = debugMegabytes * MB;
                mock.builds.Add( new Shipyard.Build
                {
                    folder = folder,
                    ship = folder + "/build",
                    debug = folder + "/debug",
                    description = $"{version} ({code}) {tag} {mock.profile}",
                    tags = new List<string> { tag },
                    metrics = metrics.ToList(),
                } );
                mock.sizes[folder] = megabytes * MB;
            }
            ShipMetric[] Times( double total, double addressables, double player, double shaders, double ship ) => new[]
            {
                new ShipMetric( "total", total, "s" ), new ShipMetric( "addressables", addressables, "s" ),
                new ShipMetric( "player", player, "s" ), new ShipMetric( "shaders", shaders, "CPU min" ), new ShipMetric( "ship folder", ship, "s" ),
            };
            Build( OUTPUT, "1.4.2", mock.code, ObfuscatorTag, 3742, 2400, Times( 588, 74, 412, 38.5, 0.1 ) );
            Build( OUTPUT, "1.4.1", Code( 26, "c41" ), ObfuscatorTag, 1318, 0, Times( 214, 21, 171, 2.1, 0.1 ) );
            Build( OUTPUT, "1.4.1", Code( 29, "c41" ), "plain", 1296, 0, Times( 163, 20, 128, 1.8, 0.1 ) );
            Build( mock.backupRoot, "1.3.0", Code( 24 * 12 + 5, "9a0" ), ObfuscatorTag, 1187, 0, Times( 1630, 102, 1355, 151.2, 0.1 ) );
            mock.lastShipFolder = mock.builds[0].folder;

            // what the newest build changed since the one before it, open in the screenshot
            ShipDiff.FileChange Change( string kind, string path, double oldMB, double newMB, double changedMB ) => new ShipDiff.FileChange
                { kind = kind, path = path, oldBytes = (long)( oldMB * MB ), newBytes = (long)( newMB * MB ), changedBytes = (long)( changedMB * MB ) };
            var changes = new List<ShipDiff.FileChange>
            {
                Change( "changed", "UnityGame_Data/StreamingAssets/aa/StandaloneWindows64/track_harbor_scenes_all.bundle", 212.4, 214.9, 38 ),
                Change( "changed", "GameAssembly.dll", 61.2, 61.5, 24 ),
                Change( "added", "UnityGame_Data/StreamingAssets/aa/StandaloneWindows64/car_rally.bundle", 0, 9.6, 9.6 ),
                Change( "changed", "UnityGame_Data/il2cpp_data/Metadata/global-metadata.dat", 14.8, 14.9, 6 ),
                Change( "changed", "UnityGame_Data/StreamingAssets/aa/catalog.bin", 1.1, 1.2, 1.2 ),
                Change( "removed", "UnityGame_Data/StreamingAssets/aa/StandaloneWindows64/car_prototype.bundle", 7.3, 0, 0 ),
            };
            mock.diffs[mock.builds[0].folder] = new ShipDiff.Report
            {
                fromCode = mock.builds[1].Code,
                fromName = mock.builds[1].Name,
                shipBytes = mock.sizes[mock.builds[0].folder],
                files = 184,
                changes = changes,
                changedBytes = changes.Sum( c => c.changedBytes ),
            };

            Shipyard.ShipRecord Upload( double hoursAgo, string version, string code, string branch, string id, string commit, string tag = ObfuscatorTag ) => new Shipyard.ShipRecord
            {
                kind = "upload",
                utc = now.AddHours( -hoursAgo ).ToUniversalTime().ToString( "o" ),
                version = version,
                code = code,
                branch = branch,
                steamBuildId = id,
                commit = commit,
                tags = new[] { tag },
                machine = mock.machine,
            };
            mock.uploads = new List<Shipyard.ShipRecord>
            {
                Upload( 25.5, "1.4.1", Code( 26, "c41" ), "beta", "18273645", "c41e2a7" ),
                Upload( 24 * 6 + 3, "1.4.0", Code( 24 * 6 + 4, "e07" ), "beta", "18190322", "e07b913" ),
                Upload( 24 * 6 + 2, "1.4.0", Code( 24 * 6 + 4, "e07" ), "playtest", "18190322", "e07b913" ),
                Upload( 24 * 12 + 4, "1.3.0", Code( 24 * 12 + 5, "9a0" ), "", "18052117", "9a0d4f1" ),
            };

            mock.tail = new[]
            {
                "Logging in user 'studio_builds' to Steam Public...OK",
                "Building depot 481...",
                "Building file mapping...",
                "Scanning content 1,342.0 MB, 2,186 files (100%)",
                "Uploading content 1,342.0 MB...",
                "Uploaded 858.9 MB (64%)",
            };
            mock.status = mock.tail.Last();
            return mock;
        }

        // the tag the obfuscator extension gives an obfuscated build (its badge is 🔒 when it is in the project)
        const string ObfuscatorTag = "obf";
    }
}
