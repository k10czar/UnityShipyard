using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>What every machine shares about shipping to Steam (committed: ProjectSettings/Shipyard.asset).</summary>
    [FilePath( "ProjectSettings/Shipyard.asset", FilePathAttribute.Location.ProjectFolder )]
    public sealed class ShipyardProject : ScriptableSingleton<ShipyardProject>
    {
        [Tooltip( "The Steam app (Steamworks → App Admin)" )]
        public uint appId;
        [Tooltip( "The Windows depot of the app (Steamworks → SteamPipe → Depots)" )]
        public uint depotId;
        [Tooltip( "The Steam branch a new build goes live on (made in Steamworks first). Empty: uploaded, not set live" )]
        public string branch = "internal";
        [Tooltip( "The executable's name, without .exe (empty: the product name without spaces)" )]
        public string exeName = "";
        [Tooltip( "A scripting define the active build profile must have to upload (e.g. the Steam profile's). Empty: none" )]
        public string uploadDefine = "";

        public string Exe => ( string.IsNullOrWhiteSpace( exeName ) ? PlayerSettings.productName.Replace( " ", "" ) : exeName.Trim() ) + ".exe";
        public string DataFolder => System.IO.Path.GetFileNameWithoutExtension( Exe ) + "_Data";

        public void Save() => Save( true );
    }
}
