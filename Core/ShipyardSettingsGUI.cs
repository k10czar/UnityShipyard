using System.IO;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Each Shipyard setting drawn once, with its label and tooltip, for the window (ShipyardWindow, which spreads them over
    /// its cards) and the settings page (ShipyardSettingsProvider, which groups them by where they are saved). Each edits
    /// a ShipyardFields; the caller writes it back. Live false: the window shows its mock, and the file pickers and the
    /// login do nothing.
    /// </summary>
    public static class ShipyardSettingsGUI
    {
        // the project's, committed (ProjectSettings/Shipyard.asset)

        public static void AppId( ShipyardFields fields )
        {
            var app = EditorGUILayout.LongField( new GUIContent( "🎮 AppID", "Steamworks → App Admin (committed)" ), fields.appId );
            fields.appId = (uint)Mathf.Clamp( app, 0, uint.MaxValue );
        }

        /// <param name="exe">The executable it names now, for the tooltip.</param>
        public static void ExeName( ShipyardFields fields, string exe ) =>
            fields.exeName = EditorGUILayout.TextField( new GUIContent( "🪟 Executable name", $"Without .exe; empty: the product name without spaces ({exe}) (committed)" ), fields.exeName );

        public static void UploadDefine( ShipyardFields fields ) =>
            fields.uploadDefine = EditorGUILayout.TextField( new GUIContent( "🎮 Upload profile define", "A scripting define the active build profile must have to upload, e.g. the Steam profile's. Empty: none (committed)" ), fields.uploadDefine );

        public static void Depot( ShipyardFields fields )
        {
            var depot = EditorGUILayout.LongField( new GUIContent( "📦 Windows depot", "Steamworks → SteamPipe → Depots (committed)" ), fields.depotId );
            fields.depotId = (uint)Mathf.Clamp( depot, 0, uint.MaxValue );
        }

        public static void Branch( ShipyardFields fields, GUIStyle hint )
        {
            fields.branch = EditorGUILayout.TextField( new GUIContent( "🌿 Set live on branch", "Made in Steamworks first. Empty: uploaded, not set live. Never 'default' (committed)" ), fields.branch );
            if( string.IsNullOrWhiteSpace( fields.branch ) ) GUILayout.Label( "Uploaded builds will not be set live: pick it in Steamworks → Builds.", hint );
        }

        // this clone's (UserSettings/Shipyard.asset, never committed)

        public static void Output( ShipyardFields fields, bool live )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                fields.outputRoot = EditorGUILayout.TextField( new GUIContent( "📁 Output", "One folder per build, kept (relative to the project, or absolute)" ), fields.outputRoot );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && live )
                {
                    var chosen = EditorUtility.OpenFolderPanel( "Builds go to", fields.outputRoot, "" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.outputRoot = chosen; GUI.changed = true; }
                }
            }
        }

        /// <param name="next">The version the next build gets with it on.</param>
        public static GUIContent RaisePatchContent( string next ) =>
            new GUIContent( $" Raise patch · builds {next}", "Every Shipyard build raises the patch version first; a build that fails or is cancelled gives the number back. Unity's own Build button never raises it" );

        public static void TagBuilds( ShipyardFields fields ) =>
            fields.tagBuilds = EditorGUILayout.ToggleLeft( new GUIContent( "🏷️ Tag each build's commit in git (build/<version>-<code>)", "An annotated tag on the commit the build came from, pushed with the ShipLog records" ), fields.tagBuilds );

        public static void CommitShipLog( ShipyardFields fields ) =>
            fields.commitShipLog = EditorGUILayout.ToggleLeft( new GUIContent( "📜 Commit and push ShipLog records", "Commits the build JSON with the version and shared Shipyard settings used by the build. Upload, move and delete records are committed separately." ), fields.commitShipLog );

        // this computer's, for every project (%APPDATA%/K10/Shipyard.json)

        public static void Account( ShipyardFields fields ) =>
            fields.account = EditorGUILayout.TextField( new GUIContent( "👤 Steam account", "The account that uploads, for every project on this computer (%APPDATA%/K10/Ship.json). No password here: steamcmd keeps the login made in its terminal" ), fields.account );

        public static void SteamCmd( ShipyardFields fields, bool live )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                fields.steamCmd = EditorGUILayout.TextField( new GUIContent( "🛠️ steamcmd.exe", "Steamworks SDK: tools/ContentBuilder/builder/steamcmd.exe, for every project on this computer" ), fields.steamCmd );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && live )
                {
                    var chosen = EditorUtility.OpenFilePanel( "steamcmd.exe", Path.GetDirectoryName( fields.steamCmd ?? "" ), "exe" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.steamCmd = chosen; GUI.changed = true; }
                }
            }
        }

        public static void Login( bool live, GUIStyle hint )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                if( GUILayout.Button( new GUIContent( "🔑 Log in to steamcmd (once)", "Opens a terminal: type the password and the Steam Guard code there. steamcmd keeps the login for the uploads" ), GUILayout.Height( 22 ) ) && live )
                    Shipyard.LoginInTerminal();
                GUILayout.Label( "Password and Steam Guard are typed in the terminal, never here.", hint );
            }
        }

        /// <param name="backupRoot">Where this game's backups go now, for the tooltip.</param>
        public static void BackupBase( ShipyardFields fields, bool live, string backupRoot )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                fields.backupBase = EditorGUILayout.TextField( new GUIContent( "🗄️ Backup base folder", $"Old builds of every game go here, each in its own subfolder (this one: {backupRoot}). For every project on this computer; empty: Builds/Backup in the project" ), fields.backupBase );
                if( GUILayout.Button( "…", GUILayout.Width( 26 ) ) && live )
                {
                    var chosen = EditorUtility.OpenFolderPanel( "Backup builds of every game to", fields.backupBase, "" );
                    if( !string.IsNullOrEmpty( chosen ) ) { fields.backupBase = chosen; GUI.changed = true; }
                }
            }
        }
    }
}
