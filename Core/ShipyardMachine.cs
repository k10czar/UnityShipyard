using UnityEditor;
using UnityEngine;
using UnityEngine.Serialization;

namespace K10.Shipyard
{
    /// <summary>What only this clone knows (UserSettings/Shipyard.asset, never committed); what the whole machine shares is in ShipyardGlobal.</summary>
    [FilePath( "UserSettings/Shipyard.asset", FilePathAttribute.Location.ProjectFolder )]
    public sealed class ShipyardMachine : ScriptableSingleton<ShipyardMachine>
    {
        [Tooltip( "Where builds go: one folder per build, kept" )]
        public string outputRoot = "Builds/Ship";
        [Tooltip( "Commit and push each ShipLog record (built, uploaded, moved, deleted) as soon as it is written" )]
        public bool commitShipLog = true;
        [Tooltip( "Tag the commit each build came from (build/<version>-<code>) and push the tag" )]
        public bool tagBuilds = true;
        [Tooltip( "Every Shipyard build raises the patch version; a build that fails gives the number back" )]
        public bool raisePatch = true;
        public string lastShipFolder = "";

        // saved here before they became global (ShipyardGlobal): read once to fill %APPDATA%/K10/Ship.json
        [FormerlySerializedAs( "steamCmd" ), HideInInspector] public string legacySteamCmd;
        [FormerlySerializedAs( "account" ), HideInInspector] public string legacyAccount;
        [FormerlySerializedAs( "backupRoot" ), HideInInspector] public string legacyBackupRoot;

        public void Save() => Save( true );
    }
}
