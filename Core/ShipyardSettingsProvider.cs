using System.Linq;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Project Settings → 🛠️ K10 → 🚀 Shipyard: every Shipyard setting, grouped by where it is saved and so who shares
    /// it: the project (committed), this clone, this computer (every project on it), then the extensions' options. The
    /// window (K10 → 🚀 Shipyard → 🚀 Open) edits the same ones, drawn by ShipyardSettingsGUI.
    /// </summary>
    static class ShipyardSettingsProvider
    {
        static GUIStyle hint, group;

        [SettingsProvider]
        static SettingsProvider Create() => new SettingsProvider( "Project/K10/Shipyard", SettingsScope.Project )
        {
            label = "🚀 Shipyard",
            keywords = new[] { "shipyard", "steam", "steamcmd", "build", "upload", "depot", "branch", "shiplog" },
            guiHandler = _ => Draw(),
        };

        static void Draw()
        {
            hint ??= new GUIStyle( EditorStyles.miniLabel ) { wordWrap = true, normal = { textColor = new Color( .6f, .6f, .6f ) } };
            group ??= new GUIStyle( EditorStyles.helpBox ) { padding = new RectOffset( 10, 10, 8, 10 ) };
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 200;

            EditorGUILayout.Space( 4 );
            using( new EditorGUILayout.HorizontalScope() )
            {
                GUILayout.Label( "Builds the active build profile, checks it and uploads it to Steam.", hint );
                if( GUILayout.Button( "🚀 Open Shipyard", GUILayout.Width( 140 ) ) ) EditorApplication.ExecuteMenuItem( "K10/🚀 Shipyard/🚀 Open" );
            }

            var fields = ShipyardFields.Read();
            EditorGUI.BeginChangeCheck();

            Group( "📁 This project", "Committed with the project (ProjectSettings/Shipyard.asset): every clone ships the same game", () =>
            {
                ShipyardSettingsGUI.AppId( fields );
                ShipyardSettingsGUI.Depot( fields );
                ShipyardSettingsGUI.Branch( fields, hint );
                ShipyardSettingsGUI.ExeName( fields, ShipyardProject.instance.Exe );
                ShipyardSettingsGUI.UploadDefine( fields );
            } );

            Group( "🧬 This clone", "Only this copy of the project (UserSettings/Shipyard.asset, never committed)", () =>
            {
                ShipyardSettingsGUI.Output( fields, true );
                var version = PlayerSettings.bundleVersion;
                fields.raisePatch = EditorGUILayout.ToggleLeft( ShipyardSettingsGUI.RaisePatchContent( fields.raisePatch ? BuildStamp.Raised( version, 2 ) : version ), fields.raisePatch );
                ShipyardSettingsGUI.TagBuilds( fields );
                ShipyardSettingsGUI.CommitShipLog( fields );
            } );

            Group( "💻 This computer", $"Every project on this computer ({ShipyardGlobal.FilePath})", () =>
            {
                ShipyardSettingsGUI.Account( fields );
                ShipyardSettingsGUI.SteamCmd( fields, true );
                ShipyardSettingsGUI.Login( true, hint );
                ShipyardSettingsGUI.BackupBase( fields, true, ShipyardGlobal.BackupRoot );
            } );

            if( EditorGUI.EndChangeCheck() ) fields.Write();

            // each extension saves its own options
            if( ShipyardExtensions.Active.Any() )
                Group( "🧩 Extensions", "Options of the tools this project has (obfuscator, Health Metrics...)", () =>
                {
                    foreach( var extension in ShipyardExtensions.Active ) extension.DrawBuildOptions();
                } );

            EditorGUIUtility.labelWidth = labelWidth;
        }

        static void Group( string title, string where, System.Action fields )
        {
            EditorGUILayout.Space( 6 );
            using( new EditorGUILayout.VerticalScope( group ) )
            {
                GUILayout.Label( title, EditorStyles.boldLabel );
                GUILayout.Label( where, hint );
                EditorGUILayout.Space( 2 );
                fields();
            }
        }
    }
}
