using System.Text;
using Unity.Profiling;
using UnityEngine;

/// <summary>
/// Lightweight on-screen runtime stats overlay (FPS / Draw Calls / Batches /
/// SetPass / Triangles / Vertices) anchored to the top-right corner, with a
/// Hide/Show button. Persists across scene loads so it covers the whole game.
///
/// Usage: drop this component on any GameObject in your first scene (e.g. a
/// "_Debug" empty). It will DontDestroyOnLoad itself. F3 toggles visibility by
/// default.
///
/// Numbers come from ProfilerRecorder (UnityEngine.Profiling), which exposes
/// the same render counters the Stats window uses. Valid in the Editor and in
/// Development Builds; in release builds the counters return -1 and the rows
/// show "N/A".
/// </summary>
[DisallowMultipleComponent]
public class StatsDetailer : MonoBehaviour
{
    [Header("Display")]
    [Tooltip("Whether the stats panel is shown. The toggle button itself is always visible.")]
    public bool visible = false;

    [Tooltip("Hotkey that toggles the stats panel. Set to None to disable.")]
    public KeyCode toggleKey = KeyCode.F3;

    [Tooltip("Font size for the stats text.")]
    public int fontSize = 16;

    [Tooltip("Distance from the top-right corner of the screen.")]
    public Vector2 screenPadding = new Vector2(10f, 10f);

    [Header("FPS")]
    [Range(0.05f, 1f)]
    [Tooltip("How often the FPS readout refreshes, in seconds.")]
    public float fpsUpdateInterval = 0.25f;

    // ── FPS smoothing ─────────────────────────────────────────────────────
    private float _fps;
    private float _accumulatedFps;
    private int _accumulatedFrames;
    private float _intervalTimeLeft;

    // ── Profiler counters (Editor + Development Build) ────────────────────
    private ProfilerRecorder _drawCalls;
    private ProfilerRecorder _batches;
    private ProfilerRecorder _setPass;
    private ProfilerRecorder _triangles;
    private ProfilerRecorder _vertices;

    // ── GUI ───────────────────────────────────────────────────────────────
    private readonly StringBuilder _sb = new StringBuilder(256);
    private GUIStyle _labelStyle;
    private GUIStyle _buttonStyle;
    private GUIStyle _boxStyle;
    private Texture2D _panelTex;

    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
        _intervalTimeLeft = fpsUpdateInterval;
    }

    private void OnEnable()
    {
        _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        _batches   = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        _setPass   = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        _triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        _vertices  = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
    }

    private void OnDisable()
    {
        if (_drawCalls.Valid) _drawCalls.Dispose();
        if (_batches.Valid)   _batches.Dispose();
        if (_setPass.Valid)   _setPass.Dispose();
        if (_triangles.Valid) _triangles.Dispose();
        if (_vertices.Valid)  _vertices.Dispose();
    }

    private void OnDestroy()
    {
        if (_panelTex != null)
        {
            Destroy(_panelTex);
            _panelTex = null;
        }
    }

    private void Update()
    {
        // FPS — unscaled so it stays accurate when Time.timeScale changes.
        float dt = Time.unscaledDeltaTime;
        if (dt > 0f)
        {
            _accumulatedFps += 1f / dt;
            _accumulatedFrames++;
        }

        _intervalTimeLeft -= dt;
        if (_intervalTimeLeft <= 0f)
        {
            _fps = _accumulatedFrames > 0
                ? _accumulatedFps / _accumulatedFrames
                : 0f;
            _accumulatedFps = 0f;
            _accumulatedFrames = 0;
            _intervalTimeLeft = fpsUpdateInterval;
        }

        if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            visible = !visible;
    }

    private void EnsureStyles()
    {
        if (_panelTex == null)
        {
            _panelTex = new Texture2D(1, 1);
            _panelTex.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.72f));
            _panelTex.Apply();
        }

        if (_boxStyle == null)
        {
            _boxStyle = new GUIStyle(GUI.skin.box);
            _boxStyle.normal.background = _panelTex;
            _boxStyle.padding = new RectOffset(10, 10, 8, 8);
            _boxStyle.border = new RectOffset(0, 0, 0, 0);
        }

        if (_labelStyle == null)
        {
            _labelStyle = new GUIStyle(GUI.skin.label);
            _labelStyle.fontSize = fontSize;
            _labelStyle.normal.textColor = Color.white;
            _labelStyle.alignment = TextAnchor.UpperLeft;
            _labelStyle.fontStyle = FontStyle.Bold;
            _labelStyle.richText = true;
            _labelStyle.wordWrap = false;
        }

        if (_buttonStyle == null)
        {
            _buttonStyle = new GUIStyle(GUI.skin.button);
            _buttonStyle.fontSize = Mathf.Max(10, fontSize - 2);
            _buttonStyle.fontStyle = FontStyle.Bold;
        }
    }

    private void OnGUI()
    {
        EnsureStyles();

        const float btnW = 110f;
        const float btnH = 30f;
        const float panelW = 240f;
        const float panelH = 150f;
        const float gap = 6f;

        // ── Hide / Show button (always visible) ──────────────────────────
        Rect btnRect = new Rect(
            Screen.width - btnW - screenPadding.x,
            screenPadding.y,
            btnW,
            btnH);

        if (GUI.Button(btnRect, visible ? "Hide Stats" : "Show Stats", _buttonStyle))
            visible = !visible;

        if (!visible) return;

        // ── Stats panel (top-right, just under the button) ───────────────
        Rect panel = new Rect(
            Screen.width - panelW - screenPadding.x,
            btnRect.yMax + gap,
            panelW,
            panelH);

        GUI.Box(panel, GUIContent.none, _boxStyle);

        long draws  = _drawCalls.Valid ? _drawCalls.LastValue : -1;
        long batch  = _batches.Valid   ? _batches.LastValue   : -1;
        long sp     = _setPass.Valid   ? _setPass.LastValue   : -1;
        long tris   = _triangles.Valid ? _triangles.LastValue : -1;
        long verts  = _vertices.Valid  ? _vertices.LastValue  : -1;

        _sb.Length = 0;
        _sb.AppendFormat("<color=#7CFFA0>FPS</color>:        {0,7:0.0}\n", _fps);
        AppendStat(_sb, "Draw Calls", draws);
        AppendStat(_sb, "Batches",    batch);
        AppendStat(_sb, "SetPass",    sp);
        AppendStat(_sb, "Triangles",  tris);
        AppendStat(_sb, "Vertices",   verts);

        Rect text = new Rect(
            panel.x + 12f,
            panel.y + 8f,
            panel.width - 16f,
            panel.height - 12f);

        GUI.Label(text, _sb.ToString(), _labelStyle);
    }

    private static void AppendStat(StringBuilder sb, string label, long value)
    {
        // Right-align numbers in a fixed-width column so the panel doesn't jitter.
        if (value < 0)
            sb.AppendFormat("{0,-11}     N/A\n", label + ":");
        else
            sb.AppendFormat("{0,-11} {1,7}\n", label + ":", value);
    }
}
