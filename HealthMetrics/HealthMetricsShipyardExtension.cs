using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Ship extension for Unity Health Metrics: only there when that library is in the project. It references none of its
    /// assemblies: it looks for its type and reads the define. A build whose profile (or Player Settings) defines
    /// HEALTH_METRICS is tagged "metrics", badged, and warns before an upload by default.
    /// </summary>
    public sealed class HealthMetricsShipyardExtension : IShipyardExtension
    {
        const string DEFINE = "HEALTH_METRICS";
        public const string TAG = "metrics";

        public bool Available => Type.GetType( "HealthMetrics, K10.HealthMetrics" ) != null;
        public int Order => 20;

        static bool Measuring
        {
            get
            {
                var profile = BuildProfile.GetActiveBuildProfile();
                if( profile != null && profile.scriptingDefines.Contains( DEFINE ) ) return true;
                var target = NamedBuildTarget.FromBuildTargetGroup( EditorUserBuildSettings.selectedBuildTargetGroup );
                return PlayerSettings.GetScriptingDefineSymbols( target ).Split( ';' ).Contains( DEFINE );
            }
        }

        static string WarningKey
        {
            get
            {
                var profile = BuildProfile.GetActiveBuildProfile();
                var guid = profile == null ? "default" : AssetDatabase.AssetPathToGUID( AssetDatabase.GetAssetPath( profile ) );
                return "K10.Shipyard.IgnoreMetrics." + Hash128.Compute( $"{Application.dataPath}|{guid}|{ShipyardWindow.UploadTarget}" );
            }
        }

        public void DrawBuildOptions()
        {
            if( !Measuring ) return;
            var hint = new GUIStyle( EditorStyles.miniLabel ) { richText = true, wordWrap = true };
            GUILayout.Label( "📊 Health metrics on: the build carries the F3 panel and writes a report when it closes.".Paint( ShipText.WARN ), hint );

            var key = WarningKey;
            var ignore = EditorPrefs.GetBool( key, false );
            var label = new GUIContent( "Ignore Health Metrics upload warning",
                "Skip only the F3 warning for uploads while this profile and Steam destination are selected on this machine. Applies to existing builds too." );
            var next = EditorGUILayout.ToggleLeft( label, ignore );
            if( next != ignore ) EditorPrefs.SetBool( key, next );
        }

        public void AddChecks( List<ShipCheck> checks ) { }

        public void BeforeBuild( ShipBuildContext context )
        {
            if( Measuring ) context.tags.Add( TAG );
        }

        public void AfterBuild( ShipBuildContext context ) { }

        public void CheckShipFolder( string ship, List<string> problems ) { }

        public string Badge( IReadOnlyCollection<string> tags ) => tags.Contains( TAG ) ? "📊 metrics".Paint( ShipText.NUMBER ) : null;

        public string UploadWarning( IReadOnlyCollection<string> tags ) =>
            tags.Contains( TAG ) && !( Measuring && EditorPrefs.GetBool( WarningKey, false ) )
                ? "This build measures itself (health metrics): players would get the F3 panel and the report." : null;
    }
}
