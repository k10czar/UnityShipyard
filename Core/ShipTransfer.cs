using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// Moves a build folder without ever losing a file.
    /// - Same drive: one rename, which the file system does at once (all or nothing).
    /// - Another drive: a journal in UserSettings/ShipTransfers/ follows each step, so a crash, a cancel or a full disk
    ///   leaves something that resumes where it stopped: (1) copy every file into "{target}.partial" (each written as
    ///   .tmp and renamed when complete), (2) compare every file's SHA-256 with its source (a mismatch is copied
    ///   again), (3) rename "{target}.partial" to the target, (4) only then delete the source. Until (3) the source is
    ///   untouched; after it the target is complete and checked.
    /// An unfinished move is offered again when the editor opens, and in the Shipyard window.
    /// </summary>
    [InitializeOnLoad]
    public static class ShipTransfer
    {
        const string FOLDER = "UserSettings/ShipTransfers";

        [Serializable]
        class Journal
        {
            public string source;
            public string target;
            public string state;        // copy, verify, commit, delete
            public string startedUtc;
            public List<Entry> files = new List<Entry>();
        }

        [Serializable]
        class Entry
        {
            public string path;         // relative to the build folder
            public long size;
            public bool copied;
            public bool verified;
        }

        static ShipTransfer()
        {
            // offer an interrupted move once the editor is up (not on every script reload: only when the editor opens)
            if( SessionState.GetBool( "K10.ShipTransfer.Offered", false ) ) return;
            SessionState.SetBool( "K10.ShipTransfer.Offered", true );
            EditorApplication.delayCall += () =>
            {
                var pending = Pending().ToList();
                if( pending.Count == 0 ) return;
                if( EditorUtility.DisplayDialog( "🗄️ Interrupted build move", $"{pending.Count} build move(s) did not finish:\n\n{string.Join( "\n", pending )}\n\nResume now? Nothing is lost either way: the source is deleted only after the copy is complete and checked.", "Resume", "Later" ) )
                    ResumeAll();
            };
        }

        // named after the target and its parent: two builds' debug folders are both called debug
        /// <summary>
        /// The path in its long form (\\?\): Unity's runtime cannot open a file past 260 characters otherwise, and
        /// Addressables bundles named after their assets get there (a build folder, its Data folder, a long bundle name).
        /// </summary>
        public static string Long( string path )
        {
            if( string.IsNullOrEmpty( path ) || path.StartsWith( @"\\?\" ) ) return path;
            path = Path.GetFullPath( path );
            return path.StartsWith( @"\\" ) ? @"\\?\UNC\" + path.Substring( 2 ) : @"\\?\" + path;
        }

        static string JournalPath( string target ) => Path.Combine( FOLDER, $"{Path.GetFileName( Path.GetDirectoryName( target ) )}_{Path.GetFileName( target )}.json" );

        /// <summary>The moves that did not finish ("source → target").</summary>
        public static IEnumerable<string> Pending()
        {
            if( !Directory.Exists( FOLDER ) ) yield break;
            foreach( var file in Directory.GetFiles( FOLDER, "*.json" ) )
            {
                Journal journal = null;
                try { journal = JsonUtility.FromJson<Journal>( File.ReadAllText( file ) ); } catch( Exception ) { }
                if( journal != null ) yield return $"{journal.source} → {journal.target} ({journal.state})";
            }
        }

        public static void ResumeAll()
        {
            if( !Directory.Exists( FOLDER ) ) return;
            foreach( var file in Directory.GetFiles( FOLDER, "*.json" ) )
            {
                var journal = JsonUtility.FromJson<Journal>( File.ReadAllText( file ) );
                if( journal != null && Run( journal, file ) ) Shipyard.Moved( journal.source, journal.target );
            }
        }

        /// <summary>Moves a folder into another root (under its own name, or the one given); true when it is fully there and the source is gone.</summary>
        public static bool Move( string source, string root, out string target, string name = null )
        {
            source = Path.GetFullPath( source );
            target = Path.GetFullPath( Path.Combine( root, name ?? Path.GetFileName( source ) ) );
            if( Directory.Exists( target ) ) { Debug.LogError( $"🗄️ {target} already exists" ); return false; }
            Directory.CreateDirectory( Path.GetFullPath( root ) );

            if( string.Equals( Path.GetPathRoot( source ), Path.GetPathRoot( target ), StringComparison.OrdinalIgnoreCase ) )
            {
                // same drive: a rename, all or nothing
                Directory.Move( source, target );
                return true;
            }

            var journal = new Journal
            {
                source = source,
                target = target,
                state = "copy",
                startedUtc = DateTime.UtcNow.ToString( "yyyy-MM-ddTHH:mm:ssZ" ),
                files = Directory.GetFiles( source, "*", SearchOption.AllDirectories )
                    .Select( f => new Entry { path = f.Substring( source.Length + 1 ), size = new FileInfo( f ).Length } ).ToList(),
            };
            if( !EnoughSpace( target, journal.files.Sum( f => f.size ), out var message ) )
            {
                EditorUtility.DisplayDialog( "🗄️ Not enough space", message, "OK" );
                return false;
            }
            var path = JournalPath( target );
            Save( journal, path );
            return Run( journal, path );
        }

        // free space on the target's drive against what is left to copy, with a margin (1%, at least 512 MB)
        static bool EnoughSpace( string target, long needed, out string message )
        {
            message = null;
            try
            {
                var drive = new DriveInfo( Path.GetPathRoot( Path.GetFullPath( target ) ) );
                var margin = Math.Max( 512L << 20, drive.TotalSize / 100 );
                if( drive.AvailableFreeSpace >= needed + margin ) return true;
                message = $"{drive.Name} has {drive.AvailableFreeSpace / 1048576:N0} MB free; the move needs {needed / 1048576:N0} MB plus {margin / 1048576:N0} MB to spare. Free some space and try again: nothing was changed.";
                return false;
            }
            catch( Exception e )
            {
                // a drive that cannot be measured (a network share): go on, a full disk still only pauses the move
                Debug.LogWarning( $"🗄️ Could not read the free space of {target}: {e.Message}" );
                return true;
            }
        }

        static void Save( Journal journal, string path )
        {
            Directory.CreateDirectory( FOLDER );
            var temp = path + ".tmp";
            File.WriteAllText( temp, JsonUtility.ToJson( journal ) );
            if( File.Exists( path ) ) File.Delete( path );
            File.Move( temp, path );
        }

        // runs the journal from its state to the end; false when it stopped (cancelled or failed): it can resume
        static bool Run( Journal journal, string path )
        {
            var partial = journal.target + ".partial";
            var total = Math.Max( 1, journal.files.Sum( f => f.size ) );
            var name = Path.GetFileName( journal.target );
            try
            {
                if( journal.state == "copy" )
                {
                    if( !Directory.Exists( journal.source ) ) { Debug.LogError( $"🗄️ The source {journal.source} is gone: the move cannot go on" ); return false; }
                    long done = journal.files.Where( f => f.copied ).Sum( f => f.size );
                    if( !EnoughSpace( journal.target, total - done, out var before ) )
                    {
                        EditorUtility.DisplayDialog( "🗄️ Not enough space", before + "\n\nThe move is paused and resumes from the Shipyard window.", "OK" );
                        return false;
                    }
                    var sinceSave = 0;
                    foreach( var entry in journal.files.Where( f => !f.copied ) )
                    {
                        if( EditorUtility.DisplayCancelableProgressBar( $"🗄️ Copying {name}", $"{entry.path} · {done / 1048576:N0}/{total / 1048576:N0} MB", (float)done / total ) )
                        {
                            Save( journal, path );
                            Debug.LogWarning( $"🗄️ Move of {name} paused: resume it from the Shipyard window" );
                            return false;
                        }
                        // the drive can fill up meanwhile (another program): check before each file, pause instead of failing
                        if( !EnoughSpace( journal.target, total - done, out var full ) )
                        {
                            Save( journal, path );
                            EditorUtility.DisplayDialog( "🗄️ The drive is filling up", full + "\n\nThe move is paused and resumes from the Shipyard window; the source is untouched.", "OK" );
                            return false;
                        }
                        CopyOne( journal.source, partial, entry.path );
                        entry.copied = true;
                        done += entry.size;
                        if( ++sinceSave >= 25 ) { Save( journal, path ); sinceSave = 0; }
                    }
                    journal.state = "verify";
                    Save( journal, path );
                }

                if( journal.state == "verify" )
                {
                    long done = 0;
                    foreach( var entry in journal.files )
                    {
                        done += entry.size;
                        if( entry.verified ) continue;
                        if( EditorUtility.DisplayCancelableProgressBar( $"🔍 Checking {name}", $"{entry.path} · SHA-256", (float)done / total ) )
                        {
                            Save( journal, path );
                            return false;
                        }
                        if( !Same( Path.Combine( journal.source, entry.path ), Path.Combine( partial, entry.path ) ) )
                        {
                            // copied again once; a second mismatch stops everything, the source untouched
                            CopyOne( journal.source, partial, entry.path );
                            if( !Same( Path.Combine( journal.source, entry.path ), Path.Combine( partial, entry.path ) ) )
                            {
                                Save( journal, path );
                                Debug.LogError( $"🗄️ {entry.path} does not match its source after two copies: the move stopped, {journal.source} is untouched" );
                                return false;
                            }
                        }
                        entry.verified = true;
                    }
                    journal.state = "commit";
                    Save( journal, path );
                }

                if( journal.state == "commit" )
                {
                    if( Directory.Exists( partial ) ) Directory.Move( partial, journal.target );
                    if( !Directory.Exists( journal.target ) ) { Debug.LogError( $"🗄️ {journal.target} is missing after the rename" ); return false; }
                    journal.state = "delete";
                    Save( journal, path );
                }

                if( journal.state == "delete" )
                {
                    EditorUtility.DisplayProgressBar( $"🗑️ Removing the old copy of {name}", journal.source, 1 );
                    if( Directory.Exists( journal.source ) ) Directory.Delete( Long( journal.source ), true );
                    File.Delete( path );
                }
                return true;
            }
            catch( Exception e )
            {
                Save( journal, path );
                Debug.LogError( $"🗄️ Move of {name} stopped at {journal.state}: {e.Message}. Resume it from the Shipyard window; nothing was lost." );
                return false;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // a file written whole or not at all: copied as .tmp, renamed when complete
        static void CopyOne( string source, string partial, string relative )
        {
            var to = Long( Path.Combine( partial, relative ) );
            Directory.CreateDirectory( Path.GetDirectoryName( to ) );
            File.Copy( Long( Path.Combine( source, relative ) ), to + ".tmp", true );
            if( File.Exists( to ) ) File.Delete( to );
            File.Move( to + ".tmp", to );
        }

        static bool Same( string a, string b )
        {
            a = Long( a );
            b = Long( b );
            if( !File.Exists( a ) || !File.Exists( b ) || new FileInfo( a ).Length != new FileInfo( b ).Length ) return false;
            using var sha = SHA256.Create();
            byte[] Hash( string file ) { using var stream = File.OpenRead( file ); return sha.ComputeHash( stream ); }
            return Hash( a ).SequenceEqual( Hash( b ) );
        }
    }
}
