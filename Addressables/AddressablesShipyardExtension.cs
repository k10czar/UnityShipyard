using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.AddressableAssets;

namespace K10.Shipyard
{
    /// <summary>
    /// Ship extension for projects on Addressables (compiled only when the package is there): a ship folder must hold
    /// the Addressables settings, catalog and bundles, which the player build copies into StreamingAssets/aa.
    /// </summary>
    public sealed class AddressablesShipyardExtension : IShipyardExtension
    {
        public bool Available => AddressableAssetSettingsDefaultObject.SettingsExists;
        public int Order => 0;

        public void DrawBuildOptions() { }
        public void AddChecks( List<ShipCheck> checks ) { }
        public void BeforeBuild( ShipBuildContext context ) { }
        // how long the Addressables content build took (inside the player build), from the trace Addressables writes
        public void AfterBuild( ShipBuildContext context )
        {
            var trace = Path.Combine( "Library", "com.unity.addressables", "AddressablesBuildTEP.json" );
            if( !File.Exists( trace ) || File.GetLastWriteTimeUtc( trace ) < context.started ) return;
            var match = System.Text.RegularExpressions.Regex.Match( File.ReadAllText( trace ), "\"name\": \"Building [^\"]*\", \"ph\": \"X\", \"dur\": ([\\d.]+)" );
            if( match.Success && double.TryParse( match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var micro ) )
                context.metrics.Add( new ShipMetric( "addressables", micro / 1e6, "s" ) );
        }
        public string Badge( IReadOnlyCollection<string> tags ) => null;
        public string UploadWarning( IReadOnlyCollection<string> tags ) => null;

        public void CheckShipFolder( string ship, List<string> problems )
        {
            var aa = Path.Combine( ship, ShipyardProject.instance.DataFolder, "StreamingAssets", "aa" );
            if( !File.Exists( Path.Combine( aa, "settings.json" ) ) ) problems.Add( "missing StreamingAssets/aa/settings.json: the Addressables content was not built with the player" );
            else if( !Directory.GetFiles( aa, "catalog*" ).Any() ) problems.Add( "missing the Addressables catalog in StreamingAssets/aa" );
            else if( !Directory.GetFiles( aa, "*.bundle", SearchOption.AllDirectories ).Any() ) problems.Add( "no bundles in StreamingAssets/aa" );
        }
    }
}
