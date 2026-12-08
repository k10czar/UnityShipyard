using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace K10.Shipyard
{

/// <summary>
/// Stamps every player build (the Shipyard window's and Unity's own Build button alike) with a build code:
/// 26120118KD-a1b-DT15 = the hour it was made (YYMMDDHH) and the computer that made it (its name's first two
/// letters), the first three characters of the commit it came from, and, when tracked files were changed and not
/// committed, DT and how many (DT2 is a little, DT40 a lot). Sorted by name, codes keep the order of time. The code goes
/// into StreamingAssets/build_info.txt, read at run time by BuildInfo, next to the version (Player Settings →
/// Version, raised in the Shipyard window: by hand, or its patch on every build).
/// </summary>
public sealed class BuildStamp : BuildPlayerProcessor
{
    public const string FILE = "build_info.txt";

    /// <summary>The code the next build uses; set by the Shipyard window so its folder and Steam description match.</summary>
    public static string Pending;

    // before everything else that prepares the build
    public override int callbackOrder => -100;

    /// <summary>A new build code: YYMMDDHH, two letters of this computer's name, the commit, the uncommitted files.</summary>
    public static string Make()
    {
        var letters = new string( ( Environment.MachineName ?? "" ).Where( char.IsLetterOrDigit ).Take( 2 ).ToArray() ).ToUpperInvariant().PadRight( 2, 'X' );
        var code = DateTime.Now.ToString( "yyMMddHH" ) + letters;
        var git = Shipyard.Git();
        if( git.hash == "nogit" ) return code;
        code += "-" + git.hash.Substring( 0, Math.Min( 3, git.hash.Length ) );
        var dirty = git.dirty ? Shipyard.DirtyFiles().Count : 0;
        return dirty > 0 ? $"{code}-DT{dirty}" : code;
    }

    static string preview;
    static double previewAt = -10;

    /// <summary>The code a build would get now, refreshed every few seconds (for a window that repaints often).</summary>
    public static string Preview()
    {
        if( preview == null || UnityEditor.EditorApplication.timeSinceStartup - previewAt > 3 )
        {
            preview = Make();
            previewAt = UnityEditor.EditorApplication.timeSinceStartup;
        }
        return preview;
    }

    public override void PrepareForBuild( BuildPlayerContext context )
    {
        var code = string.IsNullOrEmpty( Pending ) ? Make() : Pending;
        Pending = null;
        var folder = Path.GetFullPath( "Temp/BuildStamp" );
        Directory.CreateDirectory( folder );
        var path = Path.Combine( folder, FILE );
        File.WriteAllText( path, code );
        context.AddAdditionalPathToStreamingAssets( path, FILE );
        UnityEngine.Debug.Log( $"🏷️ Build {PlayerSettings.bundleVersion.Paint( ShipText.NUMBER )} stamped {code.Paint( ShipText.NAME )}" );
    }

    /// <summary>Raises one part of the version (0 major, 1 minor, 2 patch), zeroing the parts after it.</summary>
    public static void Bump( int part )
    {
        PlayerSettings.bundleVersion = Raised( PlayerSettings.bundleVersion, part );
        AssetDatabase.SaveAssets();
    }

    /// <summary>A version with one part raised, as Bump would leave it.</summary>
    public static string Raised( string version, int part )
    {
        var parts = version.Split( '.' ).Select( p => int.TryParse( p, out var n ) ? n : 0 ).ToList();
        while( parts.Count < 3 ) parts.Add( 0 );
        parts[part]++;
        for( int i = part + 1; i < parts.Count; i++ ) parts[i] = 0;
        return string.Join( ".", parts.Take( 3 ) );
    }
}
}
