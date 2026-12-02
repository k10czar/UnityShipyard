using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>This machine's obfuscation choice (UserSettings, never committed).</summary>
    [FilePath( "UserSettings/ShipyardObfuscator.asset", FilePathAttribute.Location.ProjectFolder )]
    public sealed class ObfuscatorShipyardSettings : ScriptableSingleton<ObfuscatorShipyardSettings>
    {
        [Tooltip( "Obfuscate the game code. Off: a faster build for iterating, never meant for players" )]
        public bool obfuscate = true;
        // the last build's mode: its Addressables bundles were patched for obfuscated names
        public bool lastBuildObfuscated;

        public void Save() => Save( true );
    }
}
