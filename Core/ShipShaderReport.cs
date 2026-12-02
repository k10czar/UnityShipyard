using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Where a build's shader compile time went, read from the editor log after the build (Unity writes one line per
    /// pass, stage and graphics API: time, variants taken from the cache, variants compiled and their CPU time).
    /// Written to shaders.txt in the build folder, the slowest logged to the Console. A clone's first build compiles
    /// everything; later ones reuse Library/ShaderCache and only compile what changed.
    /// </summary>
    public static class ShipShaderReport
    {
        static readonly Regex Shader = new Regex( "^Compiling shader \"(.+)\"" );
        static readonly Regex Pass = new Regex( @"Pass (.+?) \((\w+), (\w+)\) finished in [\d.]+ seconds\. Local cache hits (\d+).*?compiled (\d+) variants \(([\d.]+)s CPU time\)" );

        class Stats
        {
            public double cpu;
            public int compiled, cached;
            public readonly HashSet<string> apis = new HashSet<string>();
        }

        /// <summary>Where the editor log is now: read from here after the build.</summary>
        public static long Mark()
        {
            try { return File.Exists( Application.consoleLogPath ) ? new FileInfo( Application.consoleLogPath ).Length : 0; }
            catch( Exception ) { return 0; }
        }

        /// <summary>Writes shaders.txt for the build and logs the slowest shaders; returns the CPU minutes (-1: no shader compiled).</summary>
        public static double Write( string folder, long from )
        {
            string text;
            try
            {
                using var stream = new FileStream( Application.consoleLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite );
                stream.Seek( Math.Min( from, stream.Length ), SeekOrigin.Begin );
                using var reader = new StreamReader( stream );
                text = reader.ReadToEnd();
            }
            catch( Exception e ) { Debug.LogWarning( $"🎨 Could not read the editor log for the shader report: {e.Message}" ); return -1; }

            var shaders = new Dictionary<string, Stats>();
            Stats current = null;
            foreach( var line in text.Split( '\n' ) )
            {
                var shader = Shader.Match( line );
                if( shader.Success )
                {
                    if( !shaders.TryGetValue( shader.Groups[1].Value, out current ) ) shaders[shader.Groups[1].Value] = current = new Stats();
                    continue;
                }
                var pass = Pass.Match( line );
                if( !pass.Success || current == null ) continue;
                current.apis.Add( pass.Groups[3].Value );
                current.cached += int.Parse( pass.Groups[4].Value, CultureInfo.InvariantCulture );
                current.compiled += int.Parse( pass.Groups[5].Value, CultureInfo.InvariantCulture );
                current.cpu += double.Parse( pass.Groups[6].Value, CultureInfo.InvariantCulture );
            }
            if( shaders.Count == 0 ) return -1;

            var sorted = shaders.OrderByDescending( s => s.Value.cpu ).ToList();
            var cpu = sorted.Sum( s => s.Value.cpu );
            var compiled = sorted.Sum( s => s.Value.compiled );
            var cached = sorted.Sum( s => s.Value.cached );
            var apis = string.Join( ", ", sorted.SelectMany( s => s.Value.apis ).Distinct().OrderBy( a => a ) );
            var report = new StringBuilder();
            report.AppendLine( $"Shaders of this build: {cpu / 60:N1} CPU-minutes (all cores added up), {compiled} variants compiled, {cached} taken from the cache, APIs: {apis}" );
            report.AppendLine( "CPU min  compiled  cached  shader" );
            foreach( var s in sorted ) report.AppendLine( $"{s.Value.cpu / 60,7:N1}  {s.Value.compiled,8}  {s.Value.cached,6}  {s.Key}" );
            File.WriteAllText( Path.Combine( folder, "shaders.txt" ), report.ToString() );

            var slowest = string.Join( " · ", sorted.Take( 4 ).Select( s => $"{s.Key.Paint( ShipText.NAME )} {$"{s.Value.cpu / 60:N1} min".Paint( ShipText.NUMBER )}" ) );
            Debug.Log( $"🎨 Shaders: {$"{cpu / 60:N1} CPU-min".Paint( ShipText.NUMBER )}, {compiled.ToString().Paint( ShipText.NUMBER )} variants compiled, {cached.ToString().Paint( ShipText.NUMBER )} from the cache ({apis})\n🐢 {slowest}\n{"Every shader in shaders.txt in the build folder".Paint( ShipText.GRAY )}" );
            return cpu / 60;
        }
    }
}
