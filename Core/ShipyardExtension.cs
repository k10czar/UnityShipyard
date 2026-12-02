using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace K10.Shipyard
{
    /// <summary>One condition a ship build needs, passed or not.</summary>
    public struct ShipCheck
    {
        public string label;
        public bool ok;
        public string fix;          // what to do when it fails
        public bool forUpload;      // only needed to upload
        public List<string> items;  // what the fix is about, when it is a list (shown folded)
    }

    /// <summary>A build in progress, as the extensions see it.</summary>
    public sealed class ShipBuildContext
    {
        public string folder;                                   // the build folder (build/, ship/ and records inside)
        public bool succeeded;                                  // the player build itself worked (AfterBuild)
        public readonly List<string> problems = new List<string>();   // a problem fails the build
        public readonly List<string> tags = new List<string>();       // e.g. "obf": in the folder name and description
        public readonly List<Action> restore = new List<Action>();    // run after the build, whatever happened
        public DateTime started;                                       // when the ship build began (UTC)
        public readonly List<ShipMetric> metrics = new List<ShipMetric>();   // timings and counts, kept with the build and in the ShipLog
    }

    /// <summary>One measure of a build (its time, a part of it, a count), kept in build_info.txt and the ShipLog.</summary>
    [Serializable]
    public class ShipMetric
    {
        public string name;
        public double value;
        public string unit;     // s, min, MB...

        public ShipMetric() { }
        public ShipMetric( string name, double value, string unit ) { this.name = name; this.value = value; this.unit = unit; }

        public override string ToString() => unit == "s" && value >= 90 ? $"{value / 60:N1} min" : $"{value:N1} {unit}";
    }

    /// <summary>
    /// A part of the Shipyard window and pipeline that only some projects have (an obfuscator, Addressables...). Put a
    /// class implementing it in its own assembly referencing K10.Shipyard.Editor: it is found by itself. One that is not
    /// Available (its tool is missing) is skipped: no UI, no check, no step.
    /// </summary>
    public interface IShipyardExtension
    {
        /// <summary>Its tool is in this project.</summary>
        bool Available { get; }
        /// <summary>Lower runs first.</summary>
        int Order { get; }
        /// <summary>Options drawn in the Build card (EditorGUILayout).</summary>
        void DrawBuildOptions();
        /// <summary>Its conditions, added to the checklist.</summary>
        void AddChecks( List<ShipCheck> checks );
        /// <summary>Before the player build: change settings (undo them in context.restore), add tags.</summary>
        void BeforeBuild( ShipBuildContext context );
        /// <summary>After the player build: keep records, add problems.</summary>
        void AfterBuild( ShipBuildContext context );
        /// <summary>What it needs in the folder that ships.</summary>
        void CheckShipFolder( string ship, List<string> problems );
        /// <summary>A badge for a build with these tags (rich text), or null.</summary>
        string Badge( IReadOnlyCollection<string> tags );
        /// <summary>A warning before uploading a build with these tags, or null.</summary>
        string UploadWarning( IReadOnlyCollection<string> tags );
    }

    /// <summary>The extensions in this project, made once per domain.</summary>
    public static class ShipyardExtensions
    {
        static List<IShipyardExtension> all;

        public static IReadOnlyList<IShipyardExtension> All
        {
            get
            {
                if( all != null ) return all;
                all = new List<IShipyardExtension>();
                foreach( var type in TypeCache.GetTypesDerivedFrom<IShipyardExtension>() )
                {
                    if( type.IsAbstract || type.IsInterface || type.GetConstructor( Type.EmptyTypes ) == null ) continue;
                    all.Add( (IShipyardExtension)Activator.CreateInstance( type ) );
                }
                all.Sort( ( a, b ) => a.Order.CompareTo( b.Order ) );
                return all;
            }
        }

        /// <summary>Those whose tool is here.</summary>
        public static IEnumerable<IShipyardExtension> Active => All.Where( e => e.Available );
    }
}
