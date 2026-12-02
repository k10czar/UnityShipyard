using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Ship extension for Obfuscator Pro (GuardingPearSoftware, Assets/GUPS): only there when its settings file is.
    /// Talks to it through its settings file and by reflection, so this assembly needs none of its assemblies.
    /// - 🔒 obfuscated / ⚡ plain per build: flips its global switch for the build, restores the file after;
    /// - the name map is loaded and saved at the same path (ProjectSettings/ObfuscatorMapping.json), so a class keeps
    ///   its obfuscated name from build to build: Steam patches only carry what changed, builds stay compatible online,
    ///   and one map reads every crash report. A map that grew is committed alone, so every clone uses the same names;
    /// - MonoBehaviour class names are not obfuscated, so the Addressables bundles are never rewritten; if bundle
    ///   patching is turned back on, a plain build after an obfuscated one rebuilds them;
    /// - checks that classes filling [SerializeReference] fields carry [DoNotRename] (assets store their names);
    /// - keeps a copy of the map and the obfuscator's log with the build, never in what ships.
    /// </summary>
    public sealed class ObfuscatorShipyardExtension : IShipyardExtension
    {
        const string SETTINGS = "Assets/GUPS/Obfuscator/Settings/Obfuscator_Settings.json";
        const string LOG_FOLDER = "Assets/GUPS/Obfuscator/Log";
        const string DO_NOT_RENAME = "GUPS.Obfuscator.Attribute.DoNotRenameAttribute";
        public const string OBFUSCATED = "obf";
        public const string PLAIN = "plain";
        static readonly Regex GlobalSwitch = new Regex( "(\"Key\"\\s*:\\s*\"Global_Enable_Obfuscation\",\\s*\"Value\"\\s*:\\s*\")(True|False)(\")" );
        static readonly Regex MappingPath = new Regex( "\"Key\"\\s*:\\s*\"Save_Mapping_FilePath\",\\s*\"Value\"\\s*:\\s*\"([^\"]*)\"" );
        static readonly Regex PatchesBundles = new Regex( "\"Key\"\\s*:\\s*\"Enable_Try_Obfuscate_Addressables\",\\s*\"Value\"\\s*:\\s*\"True\"" );

        // where the obfuscator saves (and loads) its name map, from its own settings
        static string Mapping
        {
            get
            {
                var match = MappingPath.Match( File.ReadAllText( SETTINGS ) );
                return match.Success && match.Groups[1].Value.Length > 0 ? match.Groups[1].Value.Replace( '\\', '/' ) : "Library/Obfuscator/Mapping.json";
            }
        }

        string mappingPath;
        string mappingBefore;

        public bool Available => File.Exists( SETTINGS );
        public int Order => 10;

        public void DrawBuildOptions()
        {
            var settings = ObfuscatorShipyardSettings.instance;
            using( new EditorGUILayout.HorizontalScope() )
            {
                EditorGUILayout.PrefixLabel( "Mode" );
                var choice = GUILayout.Toolbar( settings.obfuscate ? 0 : 1, new[] { new GUIContent( "🔒 Obfuscated", "For players: the code's names are scrambled (Obfuscator Pro)" ), new GUIContent( "⚡ Plain", "Faster, for iterating: never upload it to players" ) } );
                if( ( choice == 0 ) != settings.obfuscate ) { settings.obfuscate = choice == 0; settings.Save(); }
            }
            var hint = new GUIStyle( EditorStyles.miniLabel ) { richText = true, wordWrap = true, normal = { textColor = new Color( .6f, .6f, .6f ) } };
            GUILayout.Label( settings.obfuscate
                ? "Names of classes, methods and fields are scrambled and strings hidden. The name map is kept with the build to read crash reports."
                : "⚠️ Plain build: the code keeps its names. Fine for testing, not for the public branch.".Paint( ShipText.WARN ), hint );
        }

        public void AddChecks( List<ShipCheck> checks )
        {
            if( !ObfuscatorShipyardSettings.instance.obfuscate ) return;
            var unprotected = SerializeReferenceTypesWithoutDoNotRename();
            checks.Add( new ShipCheck
            {
                label = unprotected.Count == 0 ? "Names kept for [SerializeReference]" : $"Names kept for [SerializeReference]: {unprotected.Count} classes missing",
                ok = unprotected.Count == 0,
                fix = "Assets store these class names: add [GUPS.Obfuscator.Attribute.DoNotRename] to each.",
                items = unprotected,
            } );

            // the obfuscator keeps [SerializeField] fields but not [SerializeReference] ones: their data is stored by field
            // name, so a renamed one loads empty (a car nobody could get into)
            var fields = SerializeReferenceFieldsWithoutDoNotRename();
            checks.Add( new ShipCheck
            {
                label = fields.Count == 0 ? "[SerializeReference] fields keep their names" : $"[SerializeReference] fields keep their names: {fields.Count} missing",
                ok = fields.Count == 0,
                fix = "Assets store these fields by name and the obfuscator renames them: add GUPS.Obfuscator.Attribute.DoNotRename beside [SerializeReference].",
                items = fields,
            } );
        }

        static List<string> SerializeReferenceFieldsWithoutDoNotRename()
        {
            var doNotRename = AppDomain.CurrentDomain.GetAssemblies().Select( a => a.GetType( DO_NOT_RENAME ) ).FirstOrDefault( t => t != null );
            if( doNotRename == null ) return new List<string>();
            return TypeCache.GetFieldsWithAttribute<SerializeReference>()
                .Where( f => f.DeclaringType != null && f.DeclaringType.Assembly.GetName().Name == "Assembly-CSharp" && !Attribute.IsDefined( f, doNotRename ) )
                .Select( f => $"{f.DeclaringType.FullName}.{f.Name}" ).ToList();
        }

        public void BeforeBuild( ShipBuildContext context )
        {
            var settings = ObfuscatorShipyardSettings.instance;
            var obfuscate = settings.obfuscate;
            context.tags.Add( obfuscate ? OBFUSCATED : PLAIN );

            var before = File.ReadAllText( SETTINGS );
            // bundles patched for an obfuscated build's names (only when bundle patching is on): a plain build needs them made again
            if( settings.lastBuildObfuscated && !obfuscate && PatchesBundles.IsMatch( before ) ) CleanAddressablesContent();

            File.WriteAllText( SETTINGS, GlobalSwitch.Replace( before, m => m.Groups[1].Value + ( obfuscate ? "True" : "False" ) + m.Groups[3].Value ) );
            // the committed settings stay as they were
            context.restore.Add( () => File.WriteAllText( SETTINGS, before ) );
            mappingPath = Mapping;
            mappingBefore = File.Exists( mappingPath ) ? File.ReadAllText( mappingPath ) : null;
        }

        public void AfterBuild( ShipBuildContext context )
        {
            var settings = ObfuscatorShipyardSettings.instance;
            settings.lastBuildObfuscated = settings.obfuscate && context.succeeded;
            settings.Save();
            if( !context.succeeded || !settings.obfuscate ) return;

            // the name map (to read a crash's stack trace) and the obfuscator's log go with the build, never to Steam
            var records = Path.Combine( context.folder, "obfuscation" );
            Directory.CreateDirectory( records );
            if( !File.Exists( mappingPath ) )
            {
                context.problems.Add( $"the obfuscator wrote no name map at {mappingPath}: it did not run (see its log in the Console)" );
                return;
            }
            File.Copy( mappingPath, Path.Combine( records, "Mapping.json" ), true );
            // new names joined the map: commit it alone, so every clone (and the next build) keeps them
            if( File.ReadAllText( mappingPath ) != mappingBefore ) Shipyard.CommitAlone( mappingPath, "Keep the obfuscated names of the new classes 🔒" );
            if( Directory.Exists( LOG_FOLDER ) )
                foreach( var log in Directory.GetFiles( LOG_FOLDER, "*.txt" ) )
                    File.Copy( log, Path.Combine( records, Path.GetFileName( log ) ), true );
        }

        public void CheckShipFolder( string ship, List<string> problems ) { }

        public string Badge( IReadOnlyCollection<string> tags ) =>
            tags.Contains( OBFUSCATED ) ? "🔒" : tags.Contains( PLAIN ) ? "⚡".Paint( ShipText.WARN ) : null;

        public string UploadWarning( IReadOnlyCollection<string> tags ) =>
            tags.Contains( OBFUSCATED ) ? null : "⚠️ This build is NOT obfuscated.";

        // Addressables is optional for this assembly: reached by reflection when it is there
        static void CleanAddressablesContent()
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select( a => a.GetType( "UnityEditor.AddressableAssets.Settings.AddressableAssetSettings" ) ).FirstOrDefault( t => t != null );
            var clean = type?.GetMethods().FirstOrDefault( m => m.Name == "CleanPlayerContent" && m.IsStatic && m.GetParameters().Length == 1 );
            if( clean == null ) return;
            Debug.Log( "🧹 The last build was obfuscated: rebuilding the Addressables bundles from scratch" );
            clean.Invoke( null, new object[] { null } );
        }

        static List<string> cachedUnprotected;
        static double cachedAt = -10;

        /// <summary>
        /// Game classes that can fill a [SerializeReference] field but would be renamed: assets store their class
        /// name. Only real base types count (a field typed object or T would match every class); structs and
        /// compiler-made classes cannot be held. Cached for a few seconds (it walks every type).
        /// </summary>
        static List<string> SerializeReferenceTypesWithoutDoNotRename()
        {
            if( cachedUnprotected != null && EditorApplication.timeSinceStartup - cachedAt < 5 ) return cachedUnprotected;
            var doNotRename = AppDomain.CurrentDomain.GetAssemblies().Select( a => a.GetType( DO_NOT_RENAME ) ).FirstOrDefault( t => t != null );
            var game = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault( a => a.GetName().Name == "Assembly-CSharp" );
            var result = new List<string>();
            if( doNotRename != null && game != null )
            {
                var declared = new HashSet<Type>();
                foreach( var field in TypeCache.GetFieldsWithAttribute<SerializeReference>() )
                {
                    var type = field.FieldType;
                    type = type.IsArray ? type.GetElementType() : type.IsGenericType && type.GetGenericArguments().Length == 1 ? type.GetGenericArguments()[0] : type;
                    if( type.IsGenericParameter || type == typeof( object ) || type.IsValueType || type == typeof( string ) || typeof( UnityEngine.Object ).IsAssignableFrom( type ) ) continue;
                    declared.Add( type );
                }
                foreach( var type in game.GetTypes() )
                {
                    if( type.IsAbstract || type.IsInterface || type.IsValueType || type.IsGenericTypeDefinition || type.Name.Contains( "<" )
                        || Attribute.IsDefined( type, typeof( System.Runtime.CompilerServices.CompilerGeneratedAttribute ) )
                        || typeof( UnityEngine.Object ).IsAssignableFrom( type ) || Attribute.IsDefined( type, doNotRename ) ) continue;
                    var fills = declared.Any( d => d.IsAssignableFrom( type )
                        || ( d.IsGenericType && type.GetInterfaces().Any( i => i.IsGenericType && i.GetGenericTypeDefinition() == d.GetGenericTypeDefinition() ) ) );
                    if( fills ) result.Add( type.FullName );
                }
            }
            cachedUnprotected = result;
            cachedAt = EditorApplication.timeSinceStartup;
            return result;
        }
    }
}
