using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// What belongs to the person and the machine rather than to a project or a clone, shared by every Unity editor
    /// and every project on this computer: the steamcmd path, the Steam account that uploads and the base backup folder
    /// (each game backs up in its own subfolder). Kept in %APPDATA%/K10/Shipyard.json, readable and editable by hand.
    /// Never a password: steamcmd keeps its own login.
    /// </summary>
    public static class ShipyardGlobal
    {
        [Serializable]
        class Data
        {
            public string steamCmd = "";
            public string account = "";
            public string backupBase = "";
        }

        static Data data;

        public static string FilePath => Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData ), "K10", "Shipyard.json" );
        // its name before the tool was called Shipyard: read once when the new file is not there yet
        static string OldFilePath => Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData ), "K10", "Ship.json" );

        static Data Current
        {
            get
            {
                if( data != null ) return data;
                try { data = File.Exists( FilePath ) ? JsonUtility.FromJson<Data>( File.ReadAllText( FilePath ) ) : File.Exists( OldFilePath ) ? JsonUtility.FromJson<Data>( File.ReadAllText( OldFilePath ) ) : null; if( data != null && !File.Exists( FilePath ) ) Save(); }
                catch( Exception e ) { Debug.LogWarning( $"🚀 Could not read {FilePath}: {e.Message}" ); }
                if( data == null )
                {
                    // first time on this machine: take what this clone had saved before the settings went global
                    var machine = ShipyardMachine.instance;
                    data = new Data
                    {
                        steamCmd = machine.legacySteamCmd ?? "",
                        account = machine.legacyAccount ?? "",
                        backupBase = Path.IsPathRooted( machine.legacyBackupRoot ?? "" ) ? machine.legacyBackupRoot : "",
                    };
                    if( data.steamCmd.Length + data.account.Length + data.backupBase.Length > 0 ) Save();
                }
                return data;
            }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory( Path.GetDirectoryName( FilePath ) );
                File.WriteAllText( FilePath, JsonUtility.ToJson( data, true ) );
            }
            catch( Exception e ) { Debug.LogWarning( $"🚀 Could not write {FilePath}: {e.Message}" ); }
        }

        static void Set( ref string field, string value )
        {
            value ??= "";
            if( field == value ) return;
            field = value;
            Save();
        }

        /// <summary>steamcmd.exe (the Steamworks SDK's tools/ContentBuilder/builder/steamcmd.exe, or a standalone one).</summary>
        public static string SteamCmd { get => Current.steamCmd; set => Set( ref Current.steamCmd, value ); }

        /// <summary>The Steam account that uploads (best a build account with only the SteamPipe permissions).</summary>
        public static string Account { get => Current.account; set => Set( ref Current.account, value ); }

        /// <summary>Where old builds of every game go (a bigger, slower disk); empty: Builds/Backup in the project.</summary>
        public static string BackupBase { get => Current.backupBase; set => Set( ref Current.backupBase, value ); }

        /// <summary>This game's backup folder: its own subfolder of the base, or Builds/Backup when no base is set.</summary>
        public static string BackupRoot => string.IsNullOrWhiteSpace( BackupBase ) ? "Builds/Backup" : Path.Combine( BackupBase, PlayerSettings.productName );
    }
}
