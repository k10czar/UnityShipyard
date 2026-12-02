using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace K10.Shipyard
{
    /// <summary>
    /// K10 → 🚀 Shipyard → 📸 README screenshot: opens a floating Shipyard window on the made-up game of ShipyardMock,
    /// fits it to its content, grabs what its view drew and saves it where the README points
    /// (Documentation~/shipyard-window.png beside this library; Unity skips folders ending in ~). Nothing of this
    /// project, clone or computer is shown. Take it again after changing the window.
    /// </summary>
    public static class ShipyardScreenshot
    {
        public const string FILE = "Documentation~/shipyard-window.png";
        const float WIDTH = 560;

        static ShipyardWindow window;
        static int frames;
        static int step;

        [MenuItem( "K10/🚀 Shipyard/📸 README screenshot", priority = 2 )]
        static void Take()
        {
            if( window != null ) return;
            window = ScriptableObject.CreateInstance<ShipyardWindow>();
            window.mock = ShipyardMock.Make();
            window.titleContent = new GUIContent( "🚀 Shipyard" );
            window.ShowUtility();
            window.position = new Rect( 80, 80, WIDTH, 1500 );
            frames = 0;
            step = 0;
            EditorApplication.update += Tick;
        }

        // a few editor frames between steps, so the window has laid out and painted before it is read
        static void Tick()
        {
            if( window == null ) { EditorApplication.update -= Tick; return; }
            window.Repaint();
            if( ++frames < 15 ) return;
            frames = 0;
            if( step++ == 0 )
            {
                // fit the height to the content, so no scroll bar shows and nothing is cut
                var rect = window.position;
                rect.height = Mathf.Ceil( window.contentHeight + 8 );
                window.position = rect;
                return;
            }
            EditorApplication.update -= Tick;
            try { Save( Capture( window ) ); }
            finally { window.Close(); window = null; }
        }

        // what the window's own view drew (GUIView.GrabPixels, internal): other windows over it are never read, unlike
        // reading the screen
        static Texture2D Capture( EditorWindow window )
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var view = typeof( EditorWindow ).GetField( "m_Parent", flags )?.GetValue( window );
            var grab = view?.GetType().GetMethod( "GrabPixels", flags, null, new[] { typeof( RenderTexture ), typeof( Rect ) }, null );
            if( grab == null ) throw new System.InvalidOperationException( "📸 This Unity version has no GUIView.GrabPixels: the screenshot needs another way" );

            var scale = EditorGUIUtility.pixelsPerPoint;
            var width = Mathf.RoundToInt( window.position.width * scale );
            var height = Mathf.RoundToInt( window.position.height * scale );
            var target = new RenderTexture( width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear );
            var previous = RenderTexture.active;
            try
            {
                grab.Invoke( view, new object[] { target, new Rect( 0, 0, width, height ) } );
                RenderTexture.active = target;
                var texture = new Texture2D( width, height, TextureFormat.RGB24, false );
                texture.ReadPixels( new Rect( 0, 0, width, height ), 0, 0 );
                // the view comes upside down: flip its rows
                var pixels = texture.GetPixels32();
                var flipped = new Color32[pixels.Length];
                for( int y = 0; y < height; y++ ) System.Array.Copy( pixels, y * width, flipped, ( height - 1 - y ) * width, width );
                texture.SetPixels32( flipped );
                texture.Apply();
                return texture;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate( target );
            }
        }

        static void Save( Texture2D texture )
        {
            var script = MonoScript.FromScriptableObject( window );
            var core = Path.GetDirectoryName( AssetDatabase.GetAssetPath( script ) );
            var path = Path.Combine( Path.GetDirectoryName( core ), FILE ).Replace( '\\', '/' );
            Directory.CreateDirectory( Path.GetDirectoryName( path ) );
            File.WriteAllBytes( path, texture.EncodeToPNG() );
            Debug.Log( $"📸 Shipyard screenshot {$"{texture.width}x{texture.height}".Paint( ShipText.NUMBER )} saved to {path.Paint( ShipText.NAME )}" );
            Object.DestroyImmediate( texture );
        }
    }
}
