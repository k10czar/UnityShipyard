using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace K10.Shipyard
{
/// <summary>
/// K10 → 🚀 Shipyard: builds the active profile when asked (never on a commit), checks it, keeps what ships
/// apart and uploads it with steamcmd to a Steam branch. Shows every condition as a checklist, the version and the
/// next build code, every build on this machine (move to backup, delete), the uploads and the upload's progress.
/// Two panes split by a line that drags: on top the next build, its settings and checks (cards side by side when
/// the window is wide) with the build buttons always in sight below; under them the builds, in their own scroll,
/// with a selection and the actions that take every selected build at once.
/// Extensions (IShipyardExtension) add their options, checks and badges. See Shipyard and BuildStamp.
/// A window given a ShipyardMock shows the mock's made-up game instead, acts on nothing and saves nothing (the
/// README screenshot, ShipyardScreenshot).
/// </summary>
public sealed class ShipyardWindow : EditorWindow
{
    static readonly Color Green = new Color( .35f, .8f, .45f );
    static readonly Color Red = new Color( .95f, .4f, .35f );
    static readonly Color Amber = new Color( 1f, .75f, .3f );
    static readonly Color Blue = new Color( .45f, .7f, 1f );
    static readonly Color Gray = new Color( .6f, .6f, .6f );

    List<ShipCheck> checks = new List<ShipCheck>();
    double checkedAt = -10;
    // made again after every script reload (a style kept from before would ignore a change to it)
    [System.NonSerialized] GUIStyle title, card, rich, hint, pill, big, sectionTitle, versionStyle, rightLabel, detail;

    /// <summary>A made-up game shown instead of this project (null: this project).</summary>
    [System.NonSerialized] public ShipyardMock mock;
    /// <summary>How tall the content was at the last repaint (to fit a screenshot to it).</summary>
    [System.NonSerialized] public float contentHeight;
    bool Live => mock == null;

    // this project's data, or the mock's
    string ProductName => Live ? Application.productName : mock.product;
    string Version => Live ? PlayerSettings.bundleVersion : mock.version;
    string MachineName => Live ? System.Environment.MachineName : mock.machine;
    string NextCode => Live ? BuildStamp.Preview() : mock.code;
    string SettingsFile => Live ? ShipyardGlobal.FilePath : mock.settingsFile;
    string BackupRoot => Live ? ShipyardGlobal.BackupRoot : mock.backupRoot;
    string LastShipFolder => Live ? ShipyardMachine.instance.lastShipFolder : mock.lastShipFolder;
    bool Uploading => Live ? Shipyard.Uploading : mock.uploading;
    float Progress => Live ? Shipyard.Progress : mock.progress;
    string Status => Live ? Shipyard.Status : mock.status;
    bool? LastUploadSucceeded => Live ? Shipyard.LastUploadSucceeded : null;
    string[] Tail => Live ? Shipyard.Tail : mock.tail;
    List<Shipyard.ShipRecord> Uploads() => Live ? Shipyard.Uploads() : mock.uploads;

    [MenuItem( "K10/🚀 Shipyard/🚀 Open", priority = 1 )]
    static void Open()
    {
        var window = GetWindow<ShipyardWindow>();
        window.titleContent = new GUIContent( "🚀 Shipyard" );
        window.minSize = new Vector2( 460, 520 );
    }

    void OnFocus() { checkedAt = -10; Shipyard.ForgetRecords(); builds = null; }
    void OnInspectorUpdate() { if( Uploading || ShipDiff.Jobs.Count > 0 || EditorApplication.timeSinceStartup - checkedAt > 2 ) Repaint(); }

    void Styles()
    {
        if( title != null ) return;
        title = new GUIStyle( EditorStyles.boldLabel ) { fontSize = 18, richText = true };
        sectionTitle = new GUIStyle( EditorStyles.boldLabel ) { fontSize = 13, richText = true };
        card = new GUIStyle( EditorStyles.helpBox ) { padding = new RectOffset( 10, 10, 8, 10 ), margin = new RectOffset( 6, 6, 4, 6 ) };
        rich = new GUIStyle( EditorStyles.label ) { richText = true, wordWrap = true };
        hint = new GUIStyle( EditorStyles.miniLabel ) { richText = true, wordWrap = true, normal = { textColor = Gray } };
        pill = new GUIStyle( EditorStyles.miniButton ) { richText = true, fontStyle = FontStyle.Bold, fixedHeight = 18 };
        big = new GUIStyle( GUI.skin.button ) { fontSize = 13, fontStyle = FontStyle.Bold, fixedHeight = 34, richText = true };
        // one line that never wraps: cut at the card's edge (the rest is in its tooltip)
        titleLine = new GUIStyle( rich ) { wordWrap = false, clipping = TextClipping.Clip };
        infoLine = new GUIStyle( hint ) { wordWrap = false, clipping = TextClipping.Clip };
    }

    static string Hex( Color c ) => ColorUtility.ToHtmlStringRGB( c );
    static string Paint( string text, Color c ) => $"<color=#{Hex( c )}>{text}</color>";

    void OnGUI()
    {
        // the mock is shown as an English page would show it (1.5 GB, not 1,5 GB)
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if( !Live ) System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { Draw(); }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    void Draw()
    {
        Styles();
        var fields = Live ? ShipyardFields.Read() : mock.fields;
        if( Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup - checkedAt > 2 )
        {
            checks = Live ? Shipyard.Checks() : mock.checks;
            checkedAt = EditorApplication.timeSinceStartup;
        }

        if( builds == null ) ScanBuilds();
        if( Event.current.type == EventType.Layout ) CollectDiffs();
        var repaint = Event.current.type == EventType.Repaint;
        // the mock (the README screenshot) shows every pane as tall as its content, without scroll bars
        var fit = !Live;

        // top pane: the next build, its settings and checks, the uploads; cards side by side when the window is wide
        var topHeight = fit ? topContent : Mathf.Clamp( split * position.height, MIN_TOP, Mathf.Max( MIN_TOP, position.height - MIN_BOTTOM - actionsHeight ) );
        // folded cards leave room: the top pane never takes more than its content, the builds get the rest
        if( !fit ) topHeight = Mathf.Min( topHeight, Mathf.Max( MIN_TOP, topContent ) );
        topScroll = VerticalScroll( topScroll, GUILayout.Height( topHeight ) );
        using( new EditorGUILayout.VerticalScope() )
        {
            var backupBefore = BackupRoot;
            EditorGUI.BeginChangeCheck();
            Header( fields );
            TransfersCard();
            UploadCard();
            Cards( fields );
            if( EditorGUI.EndChangeCheck() && Live )
            {
                fields.Write();
                checkedAt = -10;
                if( BackupRoot != backupBefore ) ScanBuilds();
            }
        }
        if( repaint ) topContent = GUILayoutUtility.GetLastRect().height + 4;
        EditorGUILayout.EndScrollView();

        // always in sight: what is clicked most, then the line that splits the panes
        using( new EditorGUILayout.VerticalScope() )
        {
            EditorGUILayout.Space( 4 );
            Actions();
        }
        if( repaint ) actionsHeight = GUILayoutUtility.GetLastRect().height;
        Splitter( topHeight );

        // bottom pane: the builds on this machine, the selection and what to do with it above their own scroll
        BuildsToolbar();
        buildsScroll = fit ? VerticalScroll( buildsScroll, GUILayout.Height( buildsContent ) ) : VerticalScroll( buildsScroll );
        using( new EditorGUILayout.VerticalScope() ) BuildsList();
        if( repaint ) buildsContent = GUILayoutUtility.GetLastRect().height + 4;
        EditorGUILayout.EndScrollView();
        if( repaint ) contentHeight = GUILayoutUtility.GetLastRect().yMax;
    }

    // ---------- layout ----------

    // a card's narrowest width: the window at its minimum shows one column; each CARD_WIDTH more adds one
    const float CARD_WIDTH = 440;
    const float MIN_TOP = 120, MIN_BOTTOM = 190;
    const string SPLIT_KEY = "K10.Shipyard.Split";
    Vector2 topScroll, buildsScroll;
    float split = -1, topContent = 900, buildsContent = 600, actionsHeight = 60;
    // the width of the column being drawn (the checks' chips wrap to it)
    float columnWidth = 440;

    // the vertical scroll bar's room and the cards' margins: the columns never reach under the bar
    float InnerWidth => position.width - 24;

    // a scroll that only goes up and down: the columns fit the width, so a horizontal bar would only ever show by a pixel
    static Vector2 VerticalScroll( Vector2 scroll, params GUILayoutOption[] options ) =>
        EditorGUILayout.BeginScrollView( scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, options );
    int Columns => Mathf.Clamp( (int)( InnerWidth / CARD_WIDTH ), 1, 3 );

    // the cards of the top pane in one, two or three columns, in reading order: build, checks, Steam, uploads
    void Cards( ShipyardFields fields )
    {
        var columns = Columns;
        System.Action[] cards = { () => BuildCard( fields ), ChecksCard, () => SteamCard( fields ), UploadsCard };
        var layout = columns == 1 ? new[] { new[] { 0, 1, 2, 3 } }
            : columns == 2 ? new[] { new[] { 0, 2 }, new[] { 1, 3 } }
            : new[] { new[] { 0, 3 }, new[] { 1 }, new[] { 2 } };
        columnWidth = InnerWidth / columns;
        using( new EditorGUILayout.HorizontalScope() )
            foreach( var column in layout )
                using( new EditorGUILayout.VerticalScope( GUILayout.Width( columnWidth ) ) )
                    foreach( var card in column ) cards[card]();
    }

    // the line between the panes: drag it to give one more room (kept per computer)
    void Splitter( float topHeight )
    {
        if( split < 0 ) split = EditorPrefs.GetFloat( SPLIT_KEY, .55f );
        GUILayout.Space( 2 );
        var rect = GUILayoutUtility.GetRect( 0, 10, GUILayout.ExpandWidth( true ) );
        EditorGUI.DrawRect( new Rect( rect.x + 6, rect.center.y - 1, rect.width - 12, 2 ), new Color( 0, 0, 0, .45f ) );
        // a grip of three dots in the middle, so the line reads as something to drag
        for( int dot = -1; dot <= 1; dot++ ) EditorGUI.DrawRect( new Rect( rect.center.x + dot * 7 - 1.5f, rect.center.y - 1.5f, 3, 3 ), new Color( 1, 1, 1, .45f ) );
        if( !Live ) return;
        EditorGUIUtility.AddCursorRect( rect, MouseCursor.ResizeVertical );
        var id = GUIUtility.GetControlID( FocusType.Passive );
        var e = Event.current;
        switch( e.GetTypeForControl( id ) )
        {
            case EventType.MouseDown:
                if( rect.Contains( e.mousePosition ) ) { GUIUtility.hotControl = id; e.Use(); }
                break;
            case EventType.MouseDrag:
                if( GUIUtility.hotControl != id ) break;
                split = Mathf.Clamp( ( topHeight + e.delta.y ) / position.height, .1f, .9f );
                e.Use();
                Repaint();
                break;
            case EventType.MouseUp:
                if( GUIUtility.hotControl != id ) break;
                GUIUtility.hotControl = 0;
                EditorPrefs.SetFloat( SPLIT_KEY, split );
                e.Use();
                break;
        }
    }

    // ---------- sections ----------

    // two columns: small details of the next build on the left; on the right, what is looked at most: the game,
    // its version (big) with the buttons that raise it, and the next build's code
    void Header( ShipyardFields fields )
    {
        versionStyle ??= new GUIStyle( EditorStyles.boldLabel ) { fontSize = 24, richText = true, fixedHeight = 32, alignment = TextAnchor.MiddleRight };
        rightLabel ??= new GUIStyle( rich ) { alignment = TextAnchor.MiddleRight, wordWrap = false };
        detail ??= new GUIStyle( hint ) { wordWrap = false };

        var code = NextCode;
        var parts = code.Split( '-' );
        var stamp = parts[0];
        var when = stamp.Length >= 8 ? $"{stamp.Substring( 4, 2 )}/{stamp.Substring( 2, 2 )}/{stamp.Substring( 0, 2 )} {stamp.Substring( 6, 2 )}h" : stamp;
        var who = stamp.Length > 8 ? stamp.Substring( 8 ) : "?";
        var commit = parts.Length > 1 ? parts[1] : "no git";
        var dirty = parts.Length > 2 ? parts[2] : null;

        EditorGUILayout.Space( 6 );
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 10 );
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Space( 4 );
                GUILayout.Label( $"🕒 {when}", detail );
                GUILayout.Label( $"💻 {who}  {Paint( MachineName, Gray )}", detail );
                GUILayout.Label( $"🔀 commit {commit}", detail );
                GUILayout.Label( dirty != null ? $"✏️ {Paint( $"{dirty.Substring( 2 )} uncommitted files", Amber )}" : Paint( "✅ clean", Green ), detail );
                GUILayout.Label( "ShipLog can commit a raised version with the next\nsuccessful build.", detail );
            }
            GUILayout.FlexibleSpace();
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Label( Paint( ProductName, Gray ), rightLabel );
                GUILayout.Label( $"🏷️ {Paint( Version, Amber )}", versionStyle );
                using( new EditorGUILayout.HorizontalScope() )
                {
                    GUILayout.FlexibleSpace();
                    // in the order of the version's numbers: major.minor.patch
                    if( GUILayout.Button( new GUIContent( "＋ major", "0.2.0 → 1.0.0" ), EditorStyles.miniButtonLeft, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 0 );
                    if( GUILayout.Button( new GUIContent( "＋ minor", "0.1.1 → 0.2.0" ), EditorStyles.miniButtonMid, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 1 );
                    if( GUILayout.Button( new GUIContent( "＋ patch", "0.1.0 → 0.1.1" ), EditorStyles.miniButtonRight, GUILayout.Width( 64 ) ) && Live ) BuildStamp.Bump( 2 );
                }
                using( new EditorGUILayout.HorizontalScope() )
                {
                    GUILayout.FlexibleSpace();
                    var next = fields.raisePatch ? BuildStamp.Raised( Version, 2 ) : Version;
                    fields.raisePatch = GUILayout.Toggle( fields.raisePatch, ShipyardSettingsGUI.RaisePatchContent( next ) );
                }
                GUILayout.Label( new GUIContent( Paint( code, Green ), "The code the next build gets: hour and computer, commit, uncommitted files" ), rightLabel );
            }
            GUILayout.Space( 10 );
        }
    }

    void BuildCard( ShipyardFields fields )
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( "🏗️ Build", sectionTitle );
            var profile = Live ? BuildProfile.GetActiveBuildProfile() : null;
            var profileName = Live ? profile?.name : mock.profile;
            var define = fields.uploadDefine?.Trim();
            var steam = Live ? profile != null && !string.IsNullOrEmpty( define ) && profile.scriptingDefines.Contains( define ) : mock.steamProfile;
            using( new EditorGUILayout.HorizontalScope() )
            {
                EditorGUILayout.PrefixLabel( "Profile" );
                var color = profileName == null ? Red : steam ? Green : Gray;
                GUILayout.Label( Paint( profileName != null ? $"{( steam ? "🎮" : "🪟" )} {profileName}" : "❌ none", color ), rich );
                if( GUILayout.Button( "Build Profiles…", EditorStyles.miniButton, GUILayout.Width( 100 ) ) && Live ) EditorApplication.ExecuteMenuItem( "File/Build Profiles" );
            }

            foreach( var extension in ShipyardExtensions.Active ) extension.DrawBuildOptions();

            ShipyardSettingsGUI.Output( fields, Live );
        }
    }

    void ChecksCard()
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            var build = checks.Where( c => !c.forUpload ).ToList();
            var upload = checks.Where( c => c.forUpload ).ToList();
            // all passed: one line that opens on a click; anything failing: every check, always
            var allOk = checks.All( c => c.ok );
            var open = !allOk || checksOpen;
            var arrow = allOk ? Paint( open ? "▼ " : "▶ ", Gray ) : "";
            var summary = $"{build.Count( c => c.ok )}/{build.Count} to build · {upload.Count( c => c.ok )}/{upload.Count} to upload";
            if( FoldTitle( $"{arrow}{( allOk ? "✅" : "❌" )} Checks  {Paint( summary, Gray )}" ) && allOk ) checksOpen = !checksOpen;
            if( open ) foreach( var check in checks ) CheckRow( check );
        }
    }

    bool checksOpen;
    const string STEAM_OPEN_KEY = "K10.Shipyard.SteamOpen";

    // a card's title that answers a click (to fold the card)
    bool FoldTitle( string text )
    {
        var rect = GUILayoutUtility.GetRect( new GUIContent( text ), sectionTitle, GUILayout.ExpandWidth( true ), GUILayout.MinWidth( 0 ) );
        GUI.Label( rect, text, sectionTitle );
        if( Event.current.type != EventType.MouseDown || !rect.Contains( Event.current.mousePosition ) ) return false;
        Event.current.Use();
        return true;
    }

    readonly HashSet<string> expanded = new HashSet<string>();
    [System.NonSerialized] GUIStyle chip, foldRow;

    // a failing check folds: click the row to see its fix and, for a list, every item as a chip that opens its script
    void CheckRow( ShipCheck check )
    {
        chip ??= new GUIStyle( EditorStyles.miniButton ) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, fixedHeight = 18 };
        foldRow ??= new GUIStyle( rich ) { wordWrap = false };
        var key = check.label.Split( ':' )[0];
        var hasList = check.items != null && check.items.Count > 0;
        var foldable = !check.ok && ( hasList || check.fix.Length > 70 );
        var open = !foldable || expanded.Contains( key );
        var icon = check.ok ? "✅" : check.forUpload ? "⚪" : "❌";
        var arrow = foldable ? ( open ? "▼ " : "▶ " ) : "";
        var tag = check.forUpload ? Paint( "  ☁️ upload", Gray ) : "";
        var label = check.ok ? check.label : Paint( check.label, check.forUpload ? Amber : Red );

        var row = GUILayoutUtility.GetRect( new GUIContent( "x" ), foldRow, GUILayout.ExpandWidth( true ) );
        GUI.Label( row, $"{Paint( arrow, Gray )}{icon} {label}{tag}", foldRow );
        if( foldable && Event.current.type == EventType.MouseDown && row.Contains( Event.current.mousePosition ) )
        {
            if( !expanded.Remove( key ) ) expanded.Add( key );
            Event.current.Use();
        }
        if( check.ok || !open ) return;

        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 22 );
            using( new EditorGUILayout.VerticalScope() )
            {
                GUILayout.Label( check.fix, hint );
                if( !hasList ) return;
                const int SHOWN = 60;
                var columns = Mathf.Max( 1, (int)( ( columnWidth - 70 ) / 190 ) );
                var items = check.items.Take( SHOWN ).ToList();
                for( int i = 0; i < items.Count; i += columns )
                    using( new EditorGUILayout.HorizontalScope() )
                    {
                        for( int c = 0; c < columns; c++ )
                        {
                            if( i + c >= items.Count ) { GUILayout.FlexibleSpace(); continue; }
                            var full = items[i + c];
                            var shortName = full.Substring( full.LastIndexOf( '.' ) + 1 );
                            if( GUILayout.Button( new GUIContent( $"📄 {shortName}", $"{full}: click to open its script" ), chip, GUILayout.Width( 180 ) ) ) OpenScript( shortName );
                        }
                    }
                using( new EditorGUILayout.HorizontalScope() )
                {
                    if( check.items.Count > SHOWN ) GUILayout.Label( $"…and {check.items.Count - SHOWN} more", hint );
                    GUILayout.FlexibleSpace();
                    if( GUILayout.Button( $"📋 Copy all {check.items.Count}", EditorStyles.miniButton, GUILayout.Width( 110 ) ) )
                        EditorGUIUtility.systemCopyBuffer = string.Join( "\n", check.items );
                }
            }
        }
    }

    // the script that declares a class (a file of its name, else any script mentioning "class Name")
    static void OpenScript( string className )
    {
        var paths = AssetDatabase.FindAssets( $"t:MonoScript {className}" ).Select( AssetDatabase.GUIDToAssetPath ).ToList();
        var path = paths.FirstOrDefault( p => Path.GetFileNameWithoutExtension( p ) == className )
            ?? AssetDatabase.FindAssets( "t:MonoScript", new[] { "Assets/Codes" } ).Select( AssetDatabase.GUIDToAssetPath )
                .FirstOrDefault( p => File.ReadAllText( p ).Contains( $"class {className}" ) );
        if( path != null ) AssetDatabase.OpenAsset( AssetDatabase.LoadAssetAtPath<MonoScript>( path ) );
        else Debug.LogWarning( $"🔍 No script found for {className.Paint( ShipText.NAME )}" );
    }

    void SteamCard( ShipyardFields fields )
    {
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            // set once: folded by default (kept per computer), with what matters most in its title
            var open = EditorPrefs.GetBool( STEAM_OPEN_KEY, false ) || !Live;
            var branch = string.IsNullOrWhiteSpace( fields.branch ) ? "not set live" : $"live on {fields.branch.Trim()}";
            if( FoldTitle( $"{Paint( open ? "▼ " : "▶ ", Gray )}☁️ Steam  {Paint( $"app {fields.appId} · depot {fields.depotId} · {branch}", Gray )}" ) ) EditorPrefs.SetBool( STEAM_OPEN_KEY, !open );
            if( !open ) return;
            GUILayout.Label( "Shared settings are committed (ProjectSettings), this machine's are not (UserSettings).", hint );
            ShipyardSettingsGUI.AppId( fields );
            ShipyardSettingsGUI.ExeName( fields, Live ? ShipyardProject.instance.Exe : fields.exeName + ".exe" );
            ShipyardSettingsGUI.UploadDefine( fields );
            ShipyardSettingsGUI.Depot( fields );
            ShipyardSettingsGUI.Branch( fields, hint );

            EditorGUILayout.Space( 4 );
            GUILayout.Label( $"💻 This computer, every project ({SettingsFile})", EditorStyles.miniBoldLabel );
            ShipyardSettingsGUI.Account( fields );
            ShipyardSettingsGUI.SteamCmd( fields, Live );
            ShipyardSettingsGUI.Login( Live, hint );
            ShipyardSettingsGUI.TagBuilds( fields );
            ShipyardSettingsGUI.CommitShipLog( fields );
            ShipyardSettingsGUI.BackupBase( fields, Live, BackupRoot );
        }
    }

    void Actions()
    {
        var canBuild = checks.All( c => c.ok || c.forUpload );
        var canUpload = checks.All( c => c.ok );
        using( new EditorGUI.DisabledScope( Uploading ) )
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 6 );
            var previous = GUI.backgroundColor;
            using( new EditorGUI.DisabledScope( !canBuild ) )
            {
                GUI.backgroundColor = Blue;
                if( GUILayout.Button( new GUIContent( "🏗️ Build", "Build, check and stage. Nothing is uploaded" ), big ) && Live ) Run( upload: false );
            }
            using( new EditorGUI.DisabledScope( !canUpload ) )
            {
                GUI.backgroundColor = Green;
                if( GUILayout.Button( new GUIContent( "🚀 Build & Upload", canUpload ? "Build, check, stage and upload to Steam" : "Fix the checks above first" ), big ) && Live ) Run( upload: true );
            }
            GUI.backgroundColor = previous;
            GUILayout.Space( 6 );
        }
        AutoUploadRow();
    }

    // the safety cover: armed, an upload goes without its prompt, until Unity closes or the target changes
    void AutoUploadRow()
    {
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 8 );
            if( Live && AutoUpload )
            {
                var branch = ShipyardProject.instance.branch?.Trim();
                var where = string.IsNullOrEmpty( branch ) ? "not set live" : $"live on '{branch}'";
                GUILayout.Label( $"🔓 {Paint( "Uploads without asking", Amber )}  {Paint( $"{ShipyardGlobal.Account} · {where} · until Unity closes", Gray )}", rich );
                var previous = GUI.backgroundColor;
                GUI.backgroundColor = Amber;
                if( GUILayout.Button( new GUIContent( "🔒 Ask again", "Put the cover back: every upload asks first" ), GUILayout.Width( 100 ) ) ) DisarmAutoUpload();
                GUI.backgroundColor = previous;
            }
            else
            {
                GUILayout.FlexibleSpace();
                if( GUILayout.Button( new GUIContent( "🛡️ Upload without asking…", "Lift the cover: uploads stop asking until Unity closes. Shows the risks first" ), EditorStyles.miniButton, GUILayout.Width( 170 ) ) && Live ) ArmAutoUpload();
            }
            GUILayout.Space( 8 );
        }
    }

    const string AUTO_UPLOAD_KEY = "K10.Shipyard.AutoUpload";

    // what the cover was lifted for: another account, app, depot or branch puts it back
    public static string UploadTarget
    {
        get
        {
            var project = ShipyardProject.instance;
            return $"{ShipyardGlobal.Account}|{project.appId}|{project.depotId}|{project.branch?.Trim()}";
        }
    }

    static bool AutoUpload => SessionState.GetString( AUTO_UPLOAD_KEY, "" ) == UploadTarget;

    static void DisarmAutoUpload() => SessionState.EraseString( AUTO_UPLOAD_KEY );

    static void ArmAutoUpload()
    {
        var project = ShipyardProject.instance;
        var branch = project.branch?.Trim();
        var live = string.IsNullOrEmpty( branch )
            ? "Builds are uploaded but not set live: nobody gets them until you pick one in Steamworks."
            : $"Each upload goes live on the branch '{branch}' at once: everyone on that branch downloads it, a broken build included.";
        var message = $"🚀 Build & Upload and ☁️ Upload will send builds to Steam without asking:\n\n" +
            $"• account {ShipyardGlobal.Account}, app {project.appId}, depot {project.depotId}\n" +
            $"• {live}\n" +
            "• A build finished while you are away is uploaded without a last look.\n\n" +
            "It stays on until Unity closes, and turns off by itself if the account, app, depot or branch changes. A build an extension warns about (obfuscation off, for example) still asks.";
        if( EditorUtility.DisplayDialog( "Upload without asking?", message, "Upload without asking", "Keep asking" ) )
            SessionState.SetString( AUTO_UPLOAD_KEY, UploadTarget );
    }

    void UploadCard()
    {
        if( !Uploading && string.IsNullOrEmpty( Status ) ) return;
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            var state = Uploading ? Paint( "uploading…", Blue ) : LastUploadSucceeded == true ? Paint( "done", Green ) : Paint( "stopped", Red );
            GUILayout.Label( $"☁️ Upload  {state}", sectionTitle );
            if( Uploading )
            {
                var rect = GUILayoutUtility.GetRect( 18, 18, GUILayout.ExpandWidth( true ) );
                EditorGUI.ProgressBar( rect, Progress, $"{Progress:P0}" );
            }
            GUILayout.Label( Status, rich );
            foreach( var line in Tail ) GUILayout.Label( line, hint );
            if( Uploading && GUILayout.Button( "✖ Cancel upload", GUILayout.Width( 130 ) ) && Live ) Shipyard.CancelUpload();
        }
    }

    List<Shipyard.Build> builds;
    readonly Dictionary<string, long> sizes = new Dictionary<string, long>();
    // what each build keeps but does not ship: debug/ beside it and its parked copy (a legacy build: its whole raw output)
    readonly Dictionary<string, long> debugSizes = new Dictionary<string, long>();
    readonly Dictionary<string, bool> debugHere = new Dictionary<string, bool>();

    void ScanBuilds()
    {
        sizes.Clear();
        debugSizes.Clear();
        debugHere.Clear();
        if( !Live )
        {
            builds = mock.builds;
            foreach( var pair in mock.sizes ) sizes[pair.Key] = pair.Value;
            foreach( var pair in mock.debugSizes ) debugSizes[pair.Key] = pair.Value;
            foreach( var build in builds ) debugHere[build.folder] = DebugBytes( build ) > 0 && build.parked == null;
            diffs.Clear();
            foreach( var pair in mock.diffs ) { diffs[pair.Key] = pair.Value; diffOpen.Add( pair.Key ); }
            // the screenshot shows a selection
            if( selected.Count == 0 ) foreach( var build in builds.Skip( 1 ).Take( 2 ) ) selected.Add( build.folder );
            return;
        }
        builds = Shipyard.BuildsHere();
        foreach( var build in builds )
        {
            sizes[build.folder] = Shipyard.FolderBytes( build.folder );
            debugSizes[build.folder] = Shipyard.FolderBytes( build.debug ) + Shipyard.FolderBytes( build.parked );
            debugHere[build.folder] = Directory.Exists( build.debug );
        }
        diffs.Clear();
        foreach( var build in builds ) { var diff = ShipDiff.Load( build.folder ); if( diff != null ) diffs[build.folder] = diff; }
        selected.RemoveWhere( folder => !builds.Any( b => string.Equals( b.folder, folder, System.StringComparison.OrdinalIgnoreCase ) ) );
    }

    static string MB( long bytes ) => bytes >= 1L << 30 ? $"{bytes / (float)( 1L << 30 ):N1} GB" : $"{bytes / 1048576f:N0} MB";

    // ---------- builds: selection and what to do with many at once ----------

    // selected builds, by folder; kept across scans while the folder is there
    readonly HashSet<string> selected = new HashSet<string>( System.StringComparer.OrdinalIgnoreCase );
    int lastClicked = -1;
    [System.NonSerialized] GUIStyle toolbar;

    string BackupFull => string.IsNullOrWhiteSpace( BackupRoot ) ? null : Path.GetFullPath( BackupRoot );
    bool OnBackup( Shipyard.Build b ) => BackupFull != null && b.folder.StartsWith( BackupFull, System.StringComparison.OrdinalIgnoreCase );
    bool DebugHere( Shipyard.Build b ) => debugHere.TryGetValue( b.folder, out var here ) && here;
    bool DebugParked( Shipyard.Build b ) => b.parked != null && !DebugHere( b );
    Shipyard.ShipRecord UploadOf( Shipyard.Build b ) => Uploads().FirstOrDefault( r => r.code == b.Code && r.version == b.Version );
    long Bytes( Shipyard.Build b ) => sizes.TryGetValue( b.folder, out var v ) ? v : 0;
    long DebugBytes( Shipyard.Build b ) => debugSizes.TryGetValue( b.folder, out var v ) ? v : 0;
    List<Shipyard.Build> Selected() => builds.Where( b => selected.Contains( b.folder ) ).ToList();

    // above the builds' scroll: how many, the selection, and the actions that take every selected build. Always the
    // same order, left to right: the selection, the debug files' actions, the whole builds' actions; the rows wrap
    // when the window is narrow
    void BuildsToolbar()
    {
        toolbar ??= new GUIStyle( EditorStyles.helpBox ) { padding = new RectOffset( 8, 8, 6, 6 ), margin = new RectOffset( 6, 6, 0, 2 ) };
        var chosen = Selected();
        using( new EditorGUILayout.VerticalScope( toolbar ) )
        {
            using( new EditorGUILayout.HorizontalScope() )
            {
                GUILayout.Label( $"🗂️ Builds  {Paint( $"{builds.Count} on this machine · {MB( sizes.Values.Sum() )}", Gray )}", sectionTitle );
                GUILayout.FlexibleSpace();
                if( GUILayout.Button( new GUIContent( "🔄", "Scan again" ), EditorStyles.miniButton, GUILayout.Width( 28 ) ) ) ScanBuilds();
            }
            if( builds.Count == 0 ) return;
            var width = position.width;
            if( width >= 1380 )
                using( new EditorGUILayout.HorizontalScope() ) { SelectionControls( chosen ); Divider(); DebugActions( chosen ); Divider(); BuildActions( chosen ); GUILayout.FlexibleSpace(); }
            else if( width >= 900 )
            {
                using( new EditorGUILayout.HorizontalScope() ) { SelectionControls( chosen ); GUILayout.FlexibleSpace(); }
                using( new EditorGUILayout.HorizontalScope() ) { DebugActions( chosen ); Divider(); BuildActions( chosen ); GUILayout.FlexibleSpace(); }
            }
            else
            {
                using( new EditorGUILayout.HorizontalScope() ) { SelectionControls( chosen ); GUILayout.FlexibleSpace(); }
                using( new EditorGUILayout.HorizontalScope() ) { DebugActions( chosen ); GUILayout.FlexibleSpace(); }
                using( new EditorGUILayout.HorizontalScope() ) { BuildActions( chosen ); GUILayout.FlexibleSpace(); }
            }
        }
    }

    void Divider()
    {
        GUILayout.Space( 6 );
        var rect = GUILayoutUtility.GetRect( 1, 18, GUILayout.Width( 1 ) );
        EditorGUI.DrawRect( rect, new Color( 1, 1, 1, .12f ) );
        GUILayout.Space( 6 );
    }

    void SelectionControls( List<Shipyard.Build> chosen )
    {
        var all = chosen.Count == builds.Count;
        EditorGUI.showMixedValue = chosen.Count > 0 && !all;
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.Toggle( all, GUILayout.Width( 16 ) );
        // all selected: none; otherwise all
        if( EditorGUI.EndChangeCheck() ) Select( _ => !all );
        EditorGUI.showMixedValue = false;
        var bytes = chosen.Sum( Bytes );
        GUILayout.Label( chosen.Count == 0 ? Paint( "none selected", Gray ) : $"{Paint( $"{chosen.Count} selected", Amber )} {Paint( $"· {MB( bytes )}", Gray )}", rich, GUILayout.ExpandWidth( false ) );
        if( EditorGUILayout.DropdownButton( new GUIContent( "Select" ), FocusType.Passive, EditorStyles.miniPullDown, GUILayout.Width( 64 ) ) )
        {
            var menu = new GenericMenu();
            void Item( string label, System.Func<Shipyard.Build, bool> which ) => menu.AddItem( new GUIContent( label ), false, () => Select( which ) );
            Item( "All", _ => true );
            Item( "None", _ => false );
            menu.AddSeparator( "" );
            Item( "Not uploaded", b => UploadOf( b ) == null );
            Item( "Uploaded", b => UploadOf( b ) != null );
            menu.AddSeparator( "" );
            Item( "On this drive (not on backup)", b => !OnBackup( b ) );
            Item( "On backup", OnBackup );
            Item( "Debug beside the build", DebugHere );
            Item( "Old layout (stored twice)", b => b.legacy );
            menu.AddSeparator( "" );
            Item( "All but the newest 3", b => builds.IndexOf( b ) >= 3 );
            menu.ShowAsContext();
        }
    }

    void Select( System.Func<Shipyard.Build, bool> which )
    {
        selected.Clear();
        foreach( var b in builds.Where( which ) ) selected.Add( b.folder );
        Repaint();
    }

    // each button names its action, how many of the selected builds it takes and how much they hold; off when none.
    // The debug files' actions leave what ships in place
    void DebugActions( List<Shipyard.Build> chosen )
    {
        var debugHere = chosen.Where( DebugHere ).ToList();
        var debugAny = chosen.Where( b => DebugHere( b ) || b.parked != null ).ToList();
        var parked = chosen.Where( DebugParked ).ToList();
        var legacy = chosen.Where( b => b.legacy ).ToList();
        var backup = BackupFull;

        GUILayout.Label( Paint( "🐞 Debug files", Gray ), rich, GUILayout.ExpandWidth( false ) );
        if( legacy.Count > 0 && ActionButton( $"🧹 Slim {legacy.Count}", "Old-layout builds: keep one copy of what ships, move the debug files to debug/" ) )
            Bulk( "Slim builds", legacy, SlimQuestion( legacy ), b => Shipyard.Slim( b ) != null );
        if( parked.Count > 0 && ActionButton( $"↩️ Bring back {parked.Count}", "Move their debug files back from the backup" ) )
            Bulk( "Bring debug files back", parked, $"Bring the debug files of {parked.Count} build(s) back from the backup?", Shipyard.RestoreDebug );
        using( new EditorGUI.DisabledScope( debugHere.Count == 0 || backup == null ) )
            if( ActionButton( $"🗄️ To backup {debugHere.Count} · {MB( debugHere.Sum( DebugBytes ) )}", $"Move their debug files to {Path.Combine( backup ?? "", "ShipDebug" )}; what ships stays" ) )
                Bulk( "Debug files to backup", debugHere, ParkQuestion( debugHere ), Shipyard.ParkDebug );
        using( new EditorGUI.DisabledScope( debugAny.Count == 0 ) )
            if( ActionButton( $"🗑️ Delete {debugAny.Count}", "Delete their debug files for good; what ships stays" ) )
                Bulk( "Delete debug files", debugAny, DeleteDebugQuestion( debugAny ), Shipyard.DeleteDebug );
    }

    // the whole builds' actions; deleting them, the one that cannot be undone, is last, red and set apart
    void BuildActions( List<Shipyard.Build> chosen )
    {
        var notOnBackup = chosen.Where( b => !OnBackup( b ) ).ToList();
        var backup = BackupFull;
        GUILayout.Label( Paint( "📦 Builds", Gray ), rich, GUILayout.ExpandWidth( false ) );
        using( new EditorGUI.DisabledScope( notOnBackup.Count == 0 || backup == null ) )
            if( ActionButton( $"🗄️ To backup {notOnBackup.Count} · {MB( notOnBackup.Sum( Bytes ) )}", $"Move the whole builds to {backup}" ) )
                Bulk( "Builds to backup", notOnBackup, MoveQuestion( notOnBackup ), b => Shipyard.Move( b, backup ) );
        GUILayout.Space( 12 );
        using( new EditorGUI.DisabledScope( chosen.Count == 0 ) )
            if( ActionButton( $"🗑️ Delete builds {chosen.Count}", "Delete the whole builds for good", Red ) )
                Bulk( "Delete builds", chosen, DeleteQuestion( chosen ), Shipyard.Delete );
    }

    // the questions asked before an action, the same for one build (its ⋯ menu) and for many (the toolbar)
    static string Names( List<Shipyard.Build> list ) => $"\n\n{string.Join( "\n", list.Take( 12 ).Select( b => b.Name ) )}{( list.Count > 12 ? $"\n…and {list.Count - 12} more" : "" )}";
    string SlimQuestion( List<Shipyard.Build> list ) => $"Slim {list.Count} old-layout build(s)? What ships is kept once; the debug files move to debug/ beside it.{Names( list )}";
    string ParkQuestion( List<Shipyard.Build> list ) => $"Move the debug files of {list.Count} build(s) ({MB( list.Sum( DebugBytes ) )}) to {Path.Combine( BackupFull ?? "", "ShipDebug" )}? What ships stays, and they can be brought back.{Names( list )}";
    string DeleteDebugQuestion( List<Shipyard.Build> list )
    {
        var uploaded = list.Count( b => UploadOf( b ) != null );
        return $"Delete the debug files of {list.Count} build(s) ({MB( list.Sum( DebugBytes ) )}) for good? What ships stays.{( uploaded > 0 ? $"\n\n{uploaded} of them were uploaded: without their symbols (GameAssembly.pdb), a native crash of those versions can no longer be read." : "" )}{Names( list )}";
    }
    string MoveQuestion( List<Shipyard.Build> list ) => $"Move {list.Count} build(s) ({MB( list.Sum( Bytes ) )}) to {BackupFull}?{Names( list )}";
    string DeleteQuestion( List<Shipyard.Build> list )
    {
        var uploaded = list.Count( b => UploadOf( b ) != null );
        return $"Delete {list.Count} build(s) ({MB( list.Sum( b => Bytes( b ) + ( DebugParked( b ) ? DebugBytes( b ) : 0 ) ) )}) for good?{( uploaded > 0 ? $"\n\n{uploaded} of them were uploaded: their debug symbols and name maps go with them." : "" )}{Names( list )}";
    }

    bool ActionButton( string label, string tooltip, Color? tint = null )
    {
        var previous = GUI.backgroundColor;
        if( tint != null ) GUI.backgroundColor = tint.Value;
        var clicked = GUILayout.Button( new GUIContent( label, tooltip ), EditorStyles.miniButton, GUILayout.ExpandWidth( false ) );
        GUI.backgroundColor = previous;
        return clicked && Live;
    }

    // one action over one or many builds: asked once, done in order, stopped at the first that fails or is cancelled.
    // From a menu (outside OnGUI) the window only repaints; from a button, OnGUI stops here (the list changed)
    void Bulk( string title, List<Shipyard.Build> targets, string question, System.Func<Shipyard.Build, bool> act, bool fromMenu = false )
    {
        if( targets.Count == 0 || !EditorUtility.DisplayDialog( title, question, title, "Cancel" ) ) return;
        var done = 0;
        string stoppedAt = null;
        using( Shipyard.RecordBatch( targets.Count == 1 ? $"Log {title.ToLowerInvariant()} of build {targets[0].Version} {targets[0].Code} 📜" : $"Log {title.ToLowerInvariant()} of {targets.Count} builds 📜" ) )
        {
            try
            {
                foreach( var build in targets )
                {
                    if( EditorUtility.DisplayCancelableProgressBar( $"🗂️ {title}", $"{build.Name} · {done + 1}/{targets.Count}", (float)done / targets.Count ) ) { stoppedAt = $"{build.Name} (cancelled)"; break; }
                    if( !act( build ) ) { stoppedAt = build.Name; break; }
                    done++;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
        }
        if( stoppedAt == null ) Debug.Log( $"🗂️ {title}: {done.ToString().Paint( ShipText.NUMBER )} build(s) {"done".Paint( ShipText.GOOD )}" );
        else Debug.LogWarning( $"🗂️ {title}: {done.ToString().Paint( ShipText.NUMBER )} of {targets.Count.ToString().Paint( ShipText.NUMBER )} done, {"stopped".Paint( ShipText.WARN )} at {stoppedAt.Paint( ShipText.NAME )}: see the Console above" );
        ScanBuilds();
        Repaint();
        if( !fromMenu ) GUIUtility.ExitGUI();
    }

    // every build on this machine, one card per line, as wide as the window
    void BuildsList()
    {
        if( builds.Count == 0 ) { GUILayout.Label( "No build yet on this machine.", hint ); return; }
        var list = builds.ToList();
        for( int i = 0; i < list.Count; i++ ) BuildItem( list[i], i );
    }

    static readonly Color Selection = new Color( .45f, .7f, 1f );
    [System.NonSerialized] GUIStyle infoLine, titleLine;

    // one build in two lines: what it is, its size and place, open and play; then whether it went up, how long it
    // took (the parts in the tooltip) and its debug files. Everything else is in its ⋯ menu, as in the toolbar
    void BuildItem( Shipyard.Build build, int index )
    {
        var last = string.Equals( build.folder, LastShipFolder, System.StringComparison.OrdinalIgnoreCase );
        var onBackup = OnBackup( build );
        var upload = UploadOf( build );
        var isSelected = selected.Contains( build.folder );
        var previousColor = GUI.backgroundColor;
        if( isSelected ) GUI.backgroundColor = new Color( .6f, .8f, 1.3f );
        var scope = new EditorGUILayout.VerticalScope( EditorStyles.helpBox );
        using( scope )
        {
            GUI.backgroundColor = previousColor;
            var bytes = Bytes( build );
            using( new EditorGUILayout.HorizontalScope() )
            {
                // shift-click selects every build between this one and the last clicked
                var now = EditorGUILayout.Toggle( isSelected, GUILayout.Width( 16 ) );
                if( now != isSelected )
                {
                    if( Event.current.shift && lastClicked >= 0 && lastClicked < builds.Count )
                        for( int i = Mathf.Min( lastClicked, index ); i <= Mathf.Max( lastClicked, index ); i++ )
                            if( now ) selected.Add( builds[i].folder ); else selected.Remove( builds[i].folder );
                    else if( now ) selected.Add( build.folder );
                    else selected.Remove( build.folder );
                    lastClicked = index;
                }
                var place = onBackup ? Paint( "🗄️ backup", Blue ) : Paint( $"💾 {Path.GetPathRoot( build.folder ).TrimEnd( '\\' )}", Gray );
                var star = last ? Paint( " ★ last", Amber ) : "";
                GUILayout.Label( $"{Badges( build.tags )} {Paint( build.Version, Amber )} · {Paint( build.Code, Green )}  {Paint( MB( bytes ), Gray )}  {place}{star}", titleLine, GUILayout.MinWidth( 0 ) );
                GUILayout.FlexibleSpace();
                if( GUILayout.Button( new GUIContent( "📂", build.folder ), EditorStyles.miniButtonLeft, GUILayout.Width( 28 ) ) && Live ) EditorUtility.RevealInFinder( build.ship );
                if( GUILayout.Button( new GUIContent( "▶️", $"Play {build.Name} from its ship folder" ), EditorStyles.miniButtonMid, GUILayout.Width( 28 ) ) && Live ) Shipyard.Play( build );
                if( GUILayout.Button( new GUIContent( "⋯", "Upload, move to backup, delete…" ), EditorStyles.miniButtonRight, GUILayout.Width( 28 ) ) && Live ) BuildMenu( build, upload != null );
            }

            var went = upload != null
                ? Paint( $"☁️ {upload.Local:dd/MM HH:mm}{( string.IsNullOrEmpty( upload.branch ) ? "" : $" · {upload.branch}" )} · #{upload.steamBuildId}", Green )
                : Paint( "not uploaded", Gray );
            var total = build.Metric( "total" );
            var time = total != null ? $"  ⏱️ {Paint( total.ToString(), Blue )}" : "";
            var debugBytes = DebugBytes( build );
            var debug = build.legacy ? $"  {Paint( "⚠️ old layout: stored twice", Amber )}"
                : debugBytes == 0 ? $"  {Paint( "🐞 no debug files", Gray )}"
                : $"  🐞 {Paint( MB( debugBytes ), Gray )}{( DebugParked( build ) ? Paint( " on backup", Blue ) : "" )}";
            var parts = total != null ? string.Join( "\n", build.metrics.Where( m => m.name != "total" ).Select( m => $"{m.name} {m}" ) ) : "";
            var tooltip = $"{build.description}\n{build.folder}{( parts.Length > 0 ? $"\n\n{parts}" : "" )}";
            GUILayout.Label( new GUIContent( $"{went}{time}{debug}", tooltip ), infoLine, GUILayout.MinWidth( 0 ) );
            DiffRow( build );
        }
        // a selected card: tinted, and an accent bar on its left edge
        if( isSelected && Event.current.type == EventType.Repaint )
        {
            var r = scope.rect;
            EditorGUI.DrawRect( new Rect( r.x + 1, r.y + 2, 3, r.height - 4 ), Selection );
        }
    }

    // ---------- builds: what changed since the build before ----------

    // by build folder: the diff kept beside each build (ShipDiff), and the ones open
    readonly Dictionary<string, ShipDiff.Report> diffs = new Dictionary<string, ShipDiff.Report>( System.StringComparer.OrdinalIgnoreCase );
    readonly HashSet<string> diffOpen = new HashSet<string>( System.StringComparer.OrdinalIgnoreCase );
    [System.NonSerialized] GUIStyle diffPath, diffSize;
    const int DIFF_SHOWN = 120;

    // the comparisons that finished in the background: shown, and logged once
    void CollectDiffs()
    {
        if( !Live || ShipDiff.Jobs.Count == 0 ) return;
        foreach( var pair in ShipDiff.Jobs.Where( j => j.Value.task.IsCompleted ).ToList() )
        {
            ShipDiff.Jobs.Remove( pair.Key );
            var build = builds?.FirstOrDefault( b => string.Equals( b.folder, pair.Key, System.StringComparison.OrdinalIgnoreCase ) );
            if( pair.Value.task.IsFaulted ) Debug.LogWarning( $"🔀 Could not compare with {pair.Value.previousName.Paint( ShipText.NAME )}: {pair.Value.task.Exception?.GetBaseException().Message}" );
            else if( build?.folder != null )
            {
                diffs[pair.Key] = pair.Value.task.Result;
                ShipDiff.Log( build.Value, pair.Value.task.Result );
            }
        }
    }

    // one line under a build: how much changed since the build before it and in how many files; a click opens the
    // files, most changed first. A build made before diffs were kept is compared on a click, in the background
    void DiffRow( Shipyard.Build build )
    {
        diffs.TryGetValue( build.folder, out var report );
        ShipDiff.Job job = null;
        if( Live ) ShipDiff.Jobs.TryGetValue( build.folder, out job );
        var previous = report == null && job == null && Live ? ShipDiff.PreviousOf( build, builds ) : null;
        if( report == null && job == null && previous == null ) return;

        var open = report != null && diffOpen.Contains( build.folder );
        string text;
        if( report != null )
        {
            var arrow = report.changes.Count > 0 ? Paint( open ? "▼ " : "▶ ", Gray ) : "";
            text = report.changes.Count == 0 ? $"🔀 {Paint( $"same files as {report.fromName}", Gray )}"
                : $"{arrow}🔀 {Paint( $"{ShipDiff.Size( report.changedBytes )} changed", Blue )} {Paint( $"in {report.changes.Count} of {report.files} files · vs {report.fromName}", Gray )}";
        }
        else if( job != null ) text = $"🔀 {Paint( $"comparing with {job.previousName}… {job.progress:P0}", Blue )}";
        else text = Paint( $"▶ 🔀 compare with {previous.Value.Name}", Gray );

        var tooltip = report != null ? $"What a player would download from {report.fromName}, before Steam compresses it: the bytes no 1 MB chunk of the old file covers, wherever it moved (as SteamPipe patches).\nShip folder {ShipDiff.Size( report.shipBytes )}" : "Read both builds and compare them, in the background";
        var row = GUILayoutUtility.GetRect( new GUIContent( text ), infoLine, GUILayout.ExpandWidth( true ), GUILayout.MinWidth( 0 ) );
        GUI.Label( row, new GUIContent( text, tooltip ), infoLine );
        if( Event.current.type == EventType.MouseDown && row.Contains( Event.current.mousePosition ) )
        {
            if( report != null && report.changes.Count > 0 ) { if( !diffOpen.Remove( build.folder ) ) diffOpen.Add( build.folder ); }
            else if( previous != null ) ShipDiff.Start( build, previous.Value );
            Event.current.Use();
        }
        if( !open ) return;

        diffPath ??= new GUIStyle( infoLine ) { normal = { textColor = new Color( .8f, .8f, .8f ) } };
        diffSize ??= new GUIStyle( infoLine ) { alignment = TextAnchor.MiddleRight };
        foreach( var change in report.changes.Take( DIFF_SHOWN ) )
            using( new EditorGUILayout.HorizontalScope() )
            {
                GUILayout.Space( 22 );
                var icon = change.kind == "added" ? Paint( "＋", Green ) : change.kind == "removed" ? Paint( "－", Red ) : Paint( "✎", Amber );
                // the file's name first: a long path is cut at the right edge
                var folder = Path.GetDirectoryName( change.path )?.Replace( '\\', '/' );
                GUILayout.Label( new GUIContent( $"{icon} {Path.GetFileName( change.path )}  {Paint( folder ?? "", Gray )}", change.path ), diffPath, GUILayout.MinWidth( 0 ) );
                var size = change.kind == "added" ? Paint( $"new · {ShipDiff.Size( change.newBytes )}", Green )
                    : change.kind == "removed" ? Paint( $"removed · {ShipDiff.Size( change.oldBytes )}", Red )
                    : $"{Paint( ShipDiff.Size( change.changedBytes ), Blue )} {Paint( $"of {ShipDiff.Size( change.newBytes )}{( change.newBytes != change.oldBytes ? $" (was {ShipDiff.Size( change.oldBytes )})" : "" )}", Gray )}";
                GUILayout.Label( size, diffSize, GUILayout.Width( 210 ) );
            }
        using( new EditorGUILayout.HorizontalScope() )
        {
            GUILayout.Space( 22 );
            if( report.changes.Count > DIFF_SHOWN ) GUILayout.Label( $"…and {report.changes.Count - DIFF_SHOWN} more", hint );
            GUILayout.FlexibleSpace();
            if( GUILayout.Button( $"📋 Copy {report.changes.Count}", EditorStyles.miniButton, GUILayout.Width( 90 ) ) )
                EditorGUIUtility.systemCopyBuffer = string.Join( "\n", report.changes.Select( c => $"{c.kind}\t{c.changedBytes}\t{c.oldBytes}\t{c.newBytes}\t{c.path}" ) );
        }
    }

    // the ⋯ menu of one build: the toolbar's actions, for this build alone
    void BuildMenu( Shipyard.Build build, bool uploaded )
    {
        var one = new List<Shipyard.Build> { build };
        var backup = BackupFull;
        var menu = new GenericMenu();
        void Item( string label, bool on, GenericMenu.MenuFunction act ) { if( on ) menu.AddItem( new GUIContent( label ), false, act ); else menu.AddDisabledItem( new GUIContent( label ) ); }
        Item( "☁️ Upload to Steam…", !Uploading, () => { if( Confirm( build ) ) Shipyard.Upload( build ); } );
        menu.AddSeparator( "" );
        if( build.legacy ) Item( "🧹 Slim (keep what ships once)…", true, () => Bulk( "Slim builds", one, SlimQuestion( one ), b => Shipyard.Slim( b ) != null, true ) );
        if( DebugParked( build ) ) Item( "↩️ Bring debug files back", true, () => Bulk( "Bring debug files back", one, $"Bring the debug files of {build.Name} back from the backup?", Shipyard.RestoreDebug, true ) );
        else Item( $"🗄️ Debug files to backup ({MB( DebugBytes( build ) )})…", DebugHere( build ) && backup != null, () => Bulk( "Debug files to backup", one, ParkQuestion( one ), Shipyard.ParkDebug, true ) );
        Item( "🗑️ Delete debug files…", DebugHere( build ) || build.parked != null, () => Bulk( "Delete debug files", one, DeleteDebugQuestion( one ), Shipyard.DeleteDebug, true ) );
        menu.AddSeparator( "" );
        Item( $"🗄️ Build to backup ({MB( Bytes( build ) )})…", !OnBackup( build ) && backup != null, () => Bulk( "Builds to backup", one, MoveQuestion( one ), b => Shipyard.Move( b, backup ), true ) );
        menu.AddSeparator( "" );
        Item( "🗑️ Delete build…", true, () => Bulk( "Delete builds", one, DeleteQuestion( one ), Shipyard.Delete, true ) );
        menu.ShowAsContext();
    }

    void UploadsCard()
    {
        var records = Uploads();
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( $"📜 Uploads  {Paint( $"{records.Count} recorded in {Shipyard.LOG_FOLDER}/ · local time", Gray )}", sectionTitle );
            if( records.Count == 0 ) { GUILayout.Label( "Nothing uploaded yet.", hint ); return; }
            foreach( var record in records.Take( 8 ) )
            {
                var mode = Badges( record.tags );
                var branch = string.IsNullOrEmpty( record.branch ) ? Paint( "not live", Gray ) : Paint( record.branch, Blue );
                // one line each; the commit, the machine and uncommitted changes in the tooltip
                var dirty = record.dirty ? Paint( " ✏️", Amber ) : "";
                var tooltip = $"commit {record.commit}{( record.dirty ? " with uncommitted changes" : "" )}\nbuilt on {record.machine}\nSteam build #{record.steamBuildId}";
                GUILayout.Label( new GUIContent( $"{mode} {Paint( record.Local.ToString( "dd/MM HH:mm" ), Gray )}  {Paint( record.version, Amber )} · {Paint( record.code, Green )}{dirty}  {branch}  {Paint( $"#{record.steamBuildId}", Gray )}", tooltip ), titleLine, GUILayout.MinWidth( 0 ) );
            }
        }
    }

    // the badges the extensions give these tags (🔒 obfuscated, ⚡ plain...)
    static string Badges( IReadOnlyCollection<string> tags )
    {
        tags ??= new string[0];
        var badges = ShipyardExtensions.Active.Select( e => e.Badge( tags ) ).Where( b => !string.IsNullOrEmpty( b ) ).ToList();
        return badges.Count > 0 ? string.Join( " ", badges ) : "📦";
    }

    // a move between drives that did not finish (a crash, a cancel): resume it
    void TransfersCard()
    {
        if( !Live ) return;
        var pending = ShipTransfer.Pending().ToList();
        if( pending.Count == 0 ) return;
        using( new EditorGUILayout.VerticalScope( card ) )
        {
            GUILayout.Label( $"🗄️ {Paint( "Unfinished build move", Amber )}", sectionTitle );
            foreach( var line in pending ) GUILayout.Label( line, hint );
            GUILayout.Label( "Nothing is lost: the source is deleted only after the copy is complete and every file's SHA-256 matches.", hint );
            if( GUILayout.Button( "▶ Resume", GUILayout.Width( 120 ) ) ) { ShipTransfer.ResumeAll(); builds = null; GUIUtility.ExitGUI(); }
        }
    }

    // ---------- run ----------

    static void Run( bool upload )
    {
        var machine = ShipyardMachine.instance;
        var problems = Shipyard.Problems( upload );
        if( problems.Count > 0 ) { EditorUtility.DisplayDialog( "Ship", string.Join( "\n\n", problems ), "OK" ); return; }
        var git = Shipyard.Git();
        var dirty = git.dirty ? Shipyard.DirtyFiles() : new List<string>();
        if( dirty.Count > 0 && !EditorUtility.DisplayDialog( "Ship: uncommitted changes",
            $"These tracked files differ from commit {git.hash}, so the build would hold something no commit describes (its code, folder and tag end in -DT{dirty.Count}):\n\n{string.Join( "\n", dirty.Take( 15 ) )}{( dirty.Count > 15 ? $"\n…and {dirty.Count - 15} more" : "" )}\n\nUnity often rewrites settings and .meta files by itself on import: commit them (or discard them) for a clean build.",
            "Build anyway", "Cancel" ) ) return;
        var build = Shipyard.BuildPlayer();
        foreach( var window in Resources.FindObjectsOfTypeAll<ShipyardWindow>() ) window.builds = null;
        if( build == null ) { EditorUtility.DisplayDialog( "Ship", "The build or its check failed: see the Console.", "OK" ); return; }
        if( upload && Confirm( build.Value ) ) Shipyard.Upload( build.Value );
    }

    static bool Confirm( Shipyard.Build build )
    {
        var branch = ShipyardProject.instance.branch?.Trim();
        var live = string.IsNullOrEmpty( branch ) ? "It will not be set live on any branch." : $"It goes live on the branch '{branch}'.";
        var warnings = string.Concat( ShipyardExtensions.Active.Select( e => e.UploadWarning( build.tags ?? new List<string>() ) ).Where( w => !string.IsNullOrEmpty( w ) ).Select( w => "\n\n" + w ) );
        // armed: no prompt, unless an extension has something to say about this build
        if( AutoUpload && warnings.Length == 0 )
        {
            Debug.Log( $"🔓 Uploading {build.Name.Paint( ShipText.NAME )} without asking (armed until Unity closes)" );
            return true;
        }
        var armed = AutoUpload ? "\n\nUploads are set to go without asking, but this build has warnings." : "";
        return EditorUtility.DisplayDialog( "Upload to Steam", $"Upload {build.Name} ({build.description}) with the account {ShipyardGlobal.Account}?\n\n{live}{warnings}{armed}", "Upload", "Cancel" );
    }
}
}
