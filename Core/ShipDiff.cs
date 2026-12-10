using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace K10.Shipyard
{
    /// <summary>
    /// What changed in what ships from one build to the one before it, measured the way SteamPipe is understood to
    /// patch: the old file is cut into 1 MB chunks at fixed offsets, and the new file is scanned byte by byte with a
    /// rolling checksum (as rsync does) for any of those chunks, wherever it moved. What no old chunk covers is what a
    /// player would download (before Steam compresses it). Files are compared with the file of the same path only.
    /// Each build keeps a manifest of its chunks (ship_manifest.txt: a rolling sum and an MD5 per chunk), so a build
    /// can be compared with an older one that was deleted since, and its diff (ship_diff.json): a build never changes,
    /// so each is computed once, when the build is made or the first time it is asked for.
    /// </summary>
    public static class ShipDiff
    {
        public const string MANIFEST_FILE = "ship_manifest.txt";
        public const string DIFF_FILE = "ship_diff.json";
        const int CHUNK = 1 << 20;

        [Serializable]
        public class FileChange
        {
            public string path;         // relative to the ship folder, with /
            public string kind;         // added, removed, changed
            public long oldBytes;
            public long newBytes;
            public long changedBytes;   // what no chunk of the old file covers (all of it when added, none when removed)
        }

        [Serializable]
        public class Report
        {
            public string fromCode;
            public string fromName;
            public string utc;
            public long shipBytes;      // the whole new ship folder
            public int files;           // files in the new ship folder
            public long changedBytes;
            public List<FileChange> changes = new List<FileChange>();   // only the files that changed, most changed first
        }

        // one file of a ship folder: its size and its chunks at fixed 1 MB offsets
        sealed class Entry
        {
            public long size;
            public uint[] weak;
            public string[] strong;
        }

        // ---------- the previous build ----------

        // when a build was made: its code starts with the hour (yyMMddHH), and two builds of one hour keep folder order
        static string Key( Shipyard.Build b ) => $"{b.Code}|{SafeCreation( b.folder ):yyyyMMddHHmmss}";
        static DateTime SafeCreation( string folder ) { try { return Directory.GetCreationTimeUtc( folder ); } catch( Exception ) { return DateTime.MinValue; } }

        /// <summary>The build made just before this one with the same tags (obfuscated with obfuscated), else just before it.</summary>
        public static Shipyard.Build? PreviousOf( Shipyard.Build build, IEnumerable<Shipyard.Build> all )
        {
            var key = Key( build );
            var older = all.Where( b => !string.Equals( b.folder, build.folder, StringComparison.OrdinalIgnoreCase ) && string.CompareOrdinal( Key( b ), key ) < 0 )
                .OrderByDescending( Key, StringComparer.Ordinal ).ToList();
            var tags = Tags( build );
            foreach( var b in older ) if( Tags( b ) == tags ) return b;
            return older.Count > 0 ? older[0] : (Shipyard.Build?)null;
        }

        static string Tags( Shipyard.Build b ) => string.Join( " ", ( b.tags ?? new List<string>() ).OrderBy( t => t, StringComparer.Ordinal ) );

        // ---------- reports ----------

        /// <summary>The diff kept in a build folder, or null.</summary>
        public static Report Load( string folder )
        {
            var file = Path.Combine( folder, DIFF_FILE );
            if( !File.Exists( file ) ) return null;
            try { return JsonUtility.FromJson<Report>( File.ReadAllText( file ) ); }
            catch( Exception ) { return null; }
        }

        /// <summary>
        /// Compares a build with an older one and keeps the result in the build's folder. Safe off the main thread.
        /// progress gets the part done (0–1) and what is being read.
        /// </summary>
        public static Report Compare( Shipyard.Build build, Shipyard.Build previous, Action<float, string> progress = null )
        {
            var newFiles = ShipFiles( build.ship );
            var oldManifest = ReadManifest( previous.folder );
            var newManifest = ReadManifest( build.folder );
            // to read: each manifest not kept yet, then the files whose chunks moved or changed
            long toRead = ( newManifest == null ? newFiles.Sum( f => f.Value.Length ) : 0 )
                + ( oldManifest == null ? ShipFiles( previous.ship ).Sum( f => f.Value.Length ) : 0 );
            long done = 0;
            void Read( long bytes, string what ) { done += bytes; progress?.Invoke( toRead > 0 ? Mathf.Clamp01( (float)done / toRead ) : 1, what ); }

            if( oldManifest == null )
            {
                if( !Directory.Exists( previous.ship ) ) throw new DirectoryNotFoundException( $"{previous.Name} has no manifest and its files are gone" );
                oldManifest = WriteManifest( previous, Read );
            }
            newManifest ??= WriteManifest( build, Read );

            var changed = newManifest.Where( f => !oldManifest.TryGetValue( f.Key, out var old ) || !Same( old, f.Value ) ).ToList();
            toRead += changed.Where( f => oldManifest.ContainsKey( f.Key ) ).Sum( f => f.Value.size );

            var report = new Report
            {
                fromCode = previous.Code,
                fromName = previous.Name,
                utc = DateTime.UtcNow.ToString( "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture ),
                shipBytes = newManifest.Values.Sum( e => e.size ),
                files = newManifest.Count,
            };
            foreach( var file in changed )
            {
                if( !oldManifest.TryGetValue( file.Key, out var old ) )
                {
                    report.changes.Add( new FileChange { path = file.Key, kind = "added", newBytes = file.Value.size, changedBytes = file.Value.size } );
                    continue;
                }
                var path = Path.Combine( build.ship, file.Key );
                var bytes = UncoveredBytes( path, old, file.Value.size, read => Read( read, file.Key ) );
                report.changes.Add( new FileChange { path = file.Key, kind = "changed", oldBytes = old.size, newBytes = file.Value.size, changedBytes = bytes } );
            }
            foreach( var file in oldManifest.Where( f => !newManifest.ContainsKey( f.Key ) ) )
                report.changes.Add( new FileChange { path = file.Key, kind = "removed", oldBytes = file.Value.size } );
            report.changes = report.changes.OrderByDescending( c => c.changedBytes ).ThenByDescending( c => c.oldBytes ).ThenBy( c => c.path, StringComparer.Ordinal ).ToList();
            report.changedBytes = report.changes.Sum( c => c.changedBytes );
            File.WriteAllText( Path.Combine( build.folder, DIFF_FILE ), JsonUtility.ToJson( report, true ) );
            return report;
        }

        /// <summary>
        /// Right after a build: compares it with the build before it on this machine, with a progress bar, and logs the
        /// result. Null when there is nothing to compare with, when cancelled or when it failed (the build is fine either way).
        /// </summary>
        public static Report AtBuild( Shipyard.Build build )
        {
            var previous = PreviousOf( build, Shipyard.BuildsHere() );
            if( previous == null ) return null;
            try
            {
                var report = Compare( build, previous.Value, ( part, what ) =>
                {
                    if( EditorUtility.DisplayCancelableProgressBar( $"🔀 Comparing with {previous.Value.Name}", what, part ) ) throw new OperationCanceledException();
                } );
                Log( build, report );
                return report;
            }
            catch( OperationCanceledException ) { Debug.LogWarning( $"🔀 Diff with {previous.Value.Name.Paint( ShipText.NAME )} {"cancelled".Paint( ShipText.WARN )}: it can be made later from the build's line" ); }
            catch( Exception e ) { Debug.LogWarning( $"🔀 Could not compare with {previous.Value.Name.Paint( ShipText.NAME )}: {e.Message}" ); }
            finally { EditorUtility.ClearProgressBar(); }
            return null;
        }

        public static void Log( Shipyard.Build build, Report report )
        {
            var top = string.Join( ", ", report.changes.Where( c => c.changedBytes > 0 ).Take( 3 ).Select( c => $"{Path.GetFileName( c.path )} {Size( c.changedBytes )}" ) );
            Debug.Log( $"🔀 {build.Name.Paint( ShipText.NAME )} vs {report.fromName.Paint( ShipText.NAME )}: {Size( report.changedBytes ).Paint( ShipText.NUMBER )} changed in {report.changes.Count.ToString().Paint( ShipText.NUMBER )} of {report.files.ToString().Paint( ShipText.NUMBER )} files{( top.Length > 0 ? $" ({top})" : "" )}" );
        }

        public static string Size( long bytes ) =>
            bytes >= 1L << 30 ? $"{bytes / (float)( 1L << 30 ):N2} GB" : bytes >= 1L << 20 ? $"{bytes / 1048576f:N1} MB" : bytes > 0 ? $"{Math.Max( 1, bytes / 1024 ):N0} KB" : "0 KB";

        // ---------- in the background (a build compared after the fact) ----------

        public sealed class Job
        {
            public Task<Report> task;
            public volatile float progress;
            public string previousName;
        }

        /// <summary>The comparisons running in the background, by build folder (read and changed on the main thread only).</summary>
        public static readonly Dictionary<string, Job> Jobs = new Dictionary<string, Job>( StringComparer.OrdinalIgnoreCase );

        public static void Start( Shipyard.Build build, Shipyard.Build previous )
        {
            if( Jobs.ContainsKey( build.folder ) ) return;
            var job = new Job { previousName = previous.Name };
            job.task = Task.Run( () => Compare( build, previous, ( part, _ ) => job.progress = part ) );
            Jobs[build.folder] = job;
        }

        // ---------- manifests ----------

        static bool Same( Entry a, Entry b ) => a.size == b.size && a.strong.SequenceEqual( b.strong );

        // every file of a ship folder by its relative path, with /
        static SortedDictionary<string, FileInfo> ShipFiles( string ship )
        {
            var files = new SortedDictionary<string, FileInfo>( StringComparer.Ordinal );
            if( Directory.Exists( ship ) )
                foreach( var file in Directory.GetFiles( ship, "*", SearchOption.AllDirectories ) )
                    files[file.Substring( ship.Length + 1 ).Replace( '\\', '/' )] = new FileInfo( ShipTransfer.Long( file ) );
            return files;
        }

        // "path\tsize\tweak:md5 weak:md5..." per file
        static Dictionary<string, Entry> ReadManifest( string folder )
        {
            var file = Path.Combine( folder, MANIFEST_FILE );
            if( !File.Exists( file ) ) return null;
            var manifest = new Dictionary<string, Entry>( StringComparer.Ordinal );
            foreach( var line in File.ReadAllLines( file ) )
            {
                var parts = line.Split( '\t' );
                if( parts.Length < 3 || !long.TryParse( parts[1], out var size ) ) continue;
                var chunks = parts[2].Split( new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries );
                manifest[parts[0]] = new Entry
                {
                    size = size,
                    weak = chunks.Select( c => uint.Parse( c.Substring( 0, 8 ), NumberStyles.HexNumber ) ).ToArray(),
                    strong = chunks.Select( c => c.Substring( 9 ) ).ToArray(),
                };
            }
            return manifest;
        }

        static Dictionary<string, Entry> WriteManifest( Shipyard.Build build, Action<long, string> read )
        {
            var manifest = new Dictionary<string, Entry>( StringComparer.Ordinal );
            var text = new StringBuilder();
            var buffer = new byte[CHUNK];
            using var md5 = MD5.Create();
            foreach( var file in ShipFiles( build.ship ) )
            {
                var weak = new List<uint>();
                var strong = new List<string>();
                using( var stream = new FileStream( ShipTransfer.Long( file.Value.FullName ), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16 ) )
                    for( int n; ( n = Fill( stream, buffer ) ) > 0; )
                    {
                        weak.Add( Weak( buffer, 0, n ) );
                        strong.Add( Strong( md5, buffer, 0, n ) );
                        read( n, file.Key );
                    }
                manifest[file.Key] = new Entry { size = file.Value.Length, weak = weak.ToArray(), strong = strong.ToArray() };
                text.Append( file.Key ).Append( '\t' ).Append( file.Value.Length ).Append( '\t' )
                    .AppendJoin( " ", weak.Select( ( w, i ) => $"{w:x8}:{strong[i]}" ) ).Append( '\n' );
            }
            File.WriteAllText( Path.Combine( build.folder, MANIFEST_FILE ), text.ToString() );
            return manifest;
        }

        // ---------- the rolling match ----------

        // rsync's rolling checksum of one window: a = Σ x, b = Σ (n - i) x, both kept mod 2^32
        static uint Weak( byte[] data, int offset, int count )
        {
            uint a = 0, b = 0;
            for( int i = 0; i < count; i++ ) { a += data[offset + i]; b += a; }
            return ( a & 0xffff ) | ( b << 16 );
        }

        static string Strong( MD5 md5, byte[] data, int offset, int count ) =>
            BitConverter.ToString( md5.ComputeHash( data, offset, count ) ).Replace( "-", "" ).ToLowerInvariant();

        static int Fill( Stream stream, byte[] buffer, int offset = 0 )
        {
            var total = offset;
            for( int n; total < buffer.Length && ( n = stream.Read( buffer, total, buffer.Length - total ) ) > 0; ) total += n;
            return total - offset;
        }

        /// <summary>
        /// The bytes of the new file that no chunk of the old one covers: a 1 MB window slides over the new file one
        /// byte at a time, its rolling sum looked up among the old full chunks (an MD5 confirms); a match jumps a whole
        /// chunk. The old file's shorter last chunk can only match the new file's end.
        /// </summary>
        static long UncoveredBytes( string path, Entry old, long size, Action<long> read )
        {
            var weak = new HashSet<uint>();
            var strong = new HashSet<string>( StringComparer.Ordinal );
            var filter = new bool[1 << 16];
            var fullChunks = (int)( old.size / CHUNK );
            for( int i = 0; i < fullChunks; i++ )
            {
                weak.Add( old.weak[i] );
                strong.Add( old.strong[i] );
                filter[old.weak[i] & 0xffff] = true;
            }
            var tailLength = (int)( old.size % CHUNK );
            var tailStrong = tailLength > 0 ? old.strong[old.strong.Length - 1] : null;

            using var md5 = MD5.Create();
            using var stream = new FileStream( ShipTransfer.Long( path ), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16 );
            long matched = 0, coveredEnd = 0, reported = 0;
            if( weak.Count > 0 && size >= CHUNK )
            {
                var buffer = new byte[CHUNK * 4];
                long bufferStart = 0;
                var bufferLength = Fill( stream, buffer );
                long pos = 0;
                var fresh = true;
                uint a = 0, b = 0;
                while( pos + CHUNK <= size )
                {
                    // keep the window and the byte after it in the buffer
                    if( pos + CHUNK + 1 > bufferStart + bufferLength && bufferStart + bufferLength < size )
                    {
                        var keep = (int)( bufferStart + bufferLength - pos );
                        Buffer.BlockCopy( buffer, (int)( pos - bufferStart ), buffer, 0, keep );
                        bufferStart = pos;
                        bufferLength = keep + Fill( stream, buffer, keep );
                        read( pos - reported );
                        reported = pos;
                    }
                    var o = (int)( pos - bufferStart );
                    if( fresh )
                    {
                        a = b = 0;
                        for( int i = 0; i < CHUNK; i++ ) { a += buffer[o + i]; b += a; }
                        fresh = false;
                    }
                    var sum = ( a & 0xffff ) | ( b << 16 );
                    if( filter[sum & 0xffff] && weak.Contains( sum ) && strong.Contains( Strong( md5, buffer, o, CHUNK ) ) )
                    {
                        matched += CHUNK;
                        pos += CHUNK;
                        coveredEnd = pos;
                        fresh = true;
                        continue;
                    }
                    if( pos + CHUNK >= size ) break;
                    uint leaving = buffer[o], entering = buffer[o + CHUNK];
                    a = a - leaving + entering;
                    b = b - (uint)CHUNK * leaving + a;
                    pos++;
                }
            }
            // the old last chunk, if the new file ends with it
            if( tailStrong != null && size - coveredEnd >= tailLength )
            {
                var tail = new byte[tailLength];
                stream.Seek( size - tailLength, SeekOrigin.Begin );
                if( Fill( stream, tail ) == tailLength && Strong( md5, tail, 0, tailLength ) == tailStrong ) matched += tailLength;
            }
            read( size - reported );
            return size - matched;
        }
    }
}
