// InstructionPanel.cs
// Dark pill HUD: deep navy panels (86% opaque), white text, no border. Prompts and button bars are
// pills; pages are rounded rectangles. Written with AI assistance (Claude).
//   Page   : large panel straight ahead at eye height. Stays still in the room and
//            only follows when the viewer has turned more than followDeg away.
//   Prompt : small panel fixed just above the view centre during a session, clear of the
//            target area (targets reach about 10 deg above eye height).
//   Hint   : the same kind of panel mirrored just below the view centre: a button bar
//            ("[A] 시작") that tells the visitor which button does what.
//   Bare   : a page drawn as a pill (the language choice screen).
//   Colours: callers write rich-text colours for a dark panel; Recolour only retunes a few of them.
//   Btn    : controller-style icons for buttons (Ⓐ Ⓑ Ⓧ Ⓨ, Ⓛ Ⓡ triggers, ◀◉▶ stick).

using TMPro;
using UnityEngine;

public class InstructionPanel : MonoBehaviour
{
    // Prompt/hint distance from the view centre to the near edge, in metres at PromptDistance.
    // 0.32 m = 12 deg (study: clear of the targets); the booth demo sets it lower.
    public float promptBottom = 0.32f;

    // Overall size of every panel (text, padding, width, corners). 1 = study size; the booth demo
    // uses a smaller value so long pages fit in the headset's comfortable view.
    public static float Scale = 1f;

    // Prompt bottom edge 12 deg above the view centre (1.5 * tan 12 deg = 0.32 m): clear of targets and
    // the start marker (pitch <= 5 deg + 5-6 deg radius), but low enough to read without looking up.
    const float PageDistance = 1.6f, PromptDistance = 1.5f, followDeg = 30f;
    // Mesh colours are not gamma-converted in a linear project, hence .linear.
    static Color Lin(byte r, byte g, byte b, byte a = 255) { Color c = ((Color)new Color32(r, g, b, 255)).linear; c.a = a / 255f; return c; }
    // Deep navy at 86%: high contrast against the bright room, a hint of it shows through.
    static readonly Color Hud = Lin(16, 20, 36, 219), Accent = Lin(61, 107, 255);
    const float Radius = 0.08f, PillMax = 0.3f;
    // ~20 deg right, 24 deg down: under the button bar's right end, a little nearer so it is drawn in front.
    static readonly Vector3 CornerPos = new Vector3(0.52f, -0.62f, 1.4f);
    // New text pops in: grows from PopFrom to full size over PopSec, so a change is hard to miss.
    const float PopSec = 0.18f, PopFrom = 0.88f;
    float popT = PopSec;

    Transform eye;
    TextMeshPro tmp;
    MeshRenderer back;
    MeshFilter backMesh;
    bool isPage, placed, isHint, isCorner, isBare;
    string shown;

    public string Text => shown;

    public static InstructionPanel Create(Transform eye, Material vertexColourMaterial, TMP_FontAsset font)
    {
        var p = new GameObject("Instruction Panel").AddComponent<InstructionPanel>();
        p.eye = eye;
        var b = new GameObject("Back");
        b.transform.SetParent(p.transform, false);
        p.backMesh = b.AddComponent<MeshFilter>();
        p.backMesh.sharedMesh = new Mesh { name = "Panel" };
        p.back = b.AddComponent<MeshRenderer>();
        if (vertexColourMaterial != null) p.back.sharedMaterial = vertexColourMaterial;
        p.back.sortingOrder = 100;

        var t = new GameObject("Text");
        t.transform.SetParent(p.transform, false);
        t.transform.localPosition = new Vector3(0f, 0f, -0.005f);
        p.tmp = t.AddComponent<TextMeshPro>();
        if (font != null) p.tmp.font = font;
        p.tmp.color = Color.white;
        p.tmp.alignment = TextAlignmentOptions.Center;
        p.tmp.textWrappingMode = TextWrappingModes.Normal;
        p.tmp.sortingOrder = 101;
        p.Hide();
        return p;
    }

    /// <summary>Large page in front of the viewer, left-aligned, width in metres.</summary>
    public void ShowPage(string text, float width = 2f, bool centred = false) { isBare = false; Show(text, true, width, centred); }

    /// <summary>Text floating in front of the viewer with no panel behind it.</summary>
    public void ShowBare(string text, float width = 2f) { isBare = true; Show(text, true, width, true); }

    /// <summary>Short prompt above the target area.</summary>
    public void ShowPrompt(string text)
    {
        isHint = false; isCorner = false; isBare = false;
        if (string.IsNullOrEmpty(text)) Hide();
        else Show(text, false, 2.3f, true);
    }

    /// <summary>Button bar below the target area.</summary>
    public void ShowHint(string text)
    {
        isHint = true; isCorner = false; isBare = false;
        if (string.IsNullOrEmpty(text)) Hide();
        else Show(text, false, 2.6f, true);   // wide enough to stay on one line
    }

    /// <summary>Small pill in the lower-right corner of the view.</summary>
    public void ShowCorner(string text)
    {
        isHint = false; isCorner = true; isBare = false;
        if (string.IsNullOrEmpty(text)) Hide();
        else Show(text, false, 0.8f, true);
    }

    /// <summary>A controller button name in bold yellow, e.g. Cap("A") or Cap("트리거"). Letters become "A 버튼".
    /// (A TMP mark/highlight hid the text on the headset render, so the plain colour is used.)</summary>
    public static string Cap(string key) => $"<color=#FFC94D><b>{(key.Length == 1 ? key + " 버튼" : key)}</b></color>";
    public static string CapEn(string key) => $"<color=#FFC94D><b>{key}</b></color>";

    /// <summary>Controller-style icon for a button, by its English name: "A", "B", "X", "Y",
    /// "Left stick", "Left trigger", "Right trigger" or "Trigger" (= right).</summary>
    public static string Btn(string key)
    {
        string g = key switch
        {
            "A" => "Ⓐ", "B" => "Ⓑ", "X" => "Ⓧ", "Y" => "Ⓨ",
            "Left stick" => "◀◉▶",
            "Left trigger" => "Ⓛ",
            "Right trigger" or "Trigger" => "Ⓡ",
            _ => key,
        };
        return $"<color=#FFC94D><b><size=120%>{g}</size></b></color>";
    }

    public void Hide() { shown = ""; gameObject.SetActive(false); placed = false; }

    void Show(string text, bool page, float width, bool centred)
    {
        if (page != isPage) placed = false;
        if (text != shown || !gameObject.activeSelf) popT = 0f;
        isPage = page;
        shown = text;
        gameObject.SetActive(true);
        // The corner chip is a solid accent pill with white text, so it reads as a button on any background.
        tmp.color = Color.white;
        back.sortingOrder = isCorner ? 102 : 100;   // the chip draws over the page, not under it
        tmp.sortingOrder = isCorner ? 103 : 101;
        text = isCorner ? text.Replace("#FFC94D", "#FFFFFF") : Recolour(text);
        width *= Scale;
        tmp.fontSize = (page ? 0.82f : isCorner ? 0.7f : 0.95f) * Scale;
        tmp.alignment = centred ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
        tmp.lineSpacing = 0f;
        tmp.paragraphSpacing = page ? 22f : 4f;
        tmp.text = text;
        float pad = (page ? 0.10f : isCorner ? 0.05f : 0.08f) * Scale;
        // Prompts, button bars, the chip and the language screen are pills; pages are rounded rectangles.
        // A pill's round ends would clip the corners of the text, so pills get extra side padding.
        bool pill = !page || isBare;
        Vector2 pref = tmp.GetPreferredValues(text, width - 2f * pad, 10f);
        float h = pref.y + 2f * pad;
        float r = pill ? Mathf.Min(h / 2f, PillMax * Scale) : Radius * Scale;
        float padX = pill ? pad + r * 0.45f : pad;
        if (pill) { pref = tmp.GetPreferredValues(text, width - 2f * padX, 10f); h = pref.y + 2f * pad; r = Mathf.Min(h / 2f, PillMax * Scale); padX = pad + r * 0.45f; }
        float w = page ? width : Mathf.Min(width, pref.x + 2f * padX + 0.02f);   // pages keep their width: <pos=%> tabs need it
        tmp.rectTransform.sizeDelta = new Vector2(w - 2f * padX, h - 2f * pad);
        // TMP's preferred height over-estimates text with <pos> tabs (the setup page came out far too tall):
        // measure what was actually laid out and shrink the panel to it.
        tmp.ForceMeshUpdate();
        float laid = tmp.textBounds.size.y;
        if (laid > 0.01f && laid + 2f * pad < h)
        {
            h = laid + 2f * pad;
            if (pill) r = Mathf.Min(h / 2f, PillMax * Scale);
            tmp.rectTransform.sizeDelta = new Vector2(w - 2f * padX, h - 2f * pad);
        }
        Build(backMesh.sharedMesh, w, h, r, isCorner ? Accent : Hud);
        if (!page)
        {
            transform.SetParent(eye, false);
            float y = promptBottom + h / 2f;
            transform.localPosition = isCorner ? CornerPos : new Vector3(0f, isHint ? -y : y, PromptDistance);
            transform.localRotation = Quaternion.LookRotation(transform.localPosition);
        }
        else { transform.SetParent(null, true); Place(); }
    }

    void LateUpdate()
    {
        if (isPage) Place();
        if (popT < PopSec)
        {
            popT += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(popT / PopSec);
            transform.localScale = Vector3.one * Mathf.Lerp(PopFrom, 1f, 1f - (1f - u) * (1f - u));
        }
        else transform.localScale = Vector3.one;
    }

    void Place()
    {
        Vector3 f = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
        if (f.sqrMagnitude < 0.01f) return;   // looking straight up or down
        f.Normalize();
        Vector3 to = transform.position - eye.position;
        bool ok = placed && Mathf.Abs(to.y) < 0.35f
                  && Vector3.Angle(f, Vector3.ProjectOnPlane(to, Vector3.up)) < followDeg
                  && Mathf.Abs(to.magnitude - PageDistance) < 0.5f;
        if (ok) return;
        transform.position = eye.position + f * PageDistance;
        transform.rotation = Quaternion.LookRotation(f, Vector3.up);
        placed = true;
    }

    // Rounded rectangle, centred, facing -z. The first fan is empty (kept so the mesh layout stays fixed).
    static void Build(Mesh m, float w, float h, float r, Color fill)
    {
        const int seg = 8;
        int n = 4 * (seg + 1);
        var v = new Vector3[2 * (n + 1)]; var c = new Color[v.Length]; var tri = new int[2 * n * 3];
        Fan(v, c, tri, 0, n, seg, 0f, 0f, 0f, 0f, 0f, fill);
        Fan(v, c, tri, n + 1, n, seg, w, h, r, -0.001f, 0f, fill);
        m.Clear();
        m.vertices = v; m.colors = c; m.triangles = tri;
        m.RecalculateBounds();
    }

    // Dark HUD: button names and icons in soft blue, secondary text in cool grey; amber linear,
    // violet spring, coral danger and green success stay as written.
    static string Recolour(string t) =>
        t.Replace("#FFC94D", "#8FA6FF").Replace("#B4B6C6", "#A9B2D6").Replace("#9B98FF", "#B3A6FF");

    static void Fan(Vector3[] v, Color[] c, int[] tri, int o, int n, int seg, float w, float h, float r, float z, float cy, Color col)
    {
        v[o] = new Vector3(0f, cy, z); c[o] = col;
        int k = o + 1;
        for (int q = 0; q < 4; q++)
        {
            float sx = q == 0 || q == 3 ? 1f : -1f, sy = q < 2 ? 1f : -1f;
            for (int i = 0; i <= seg; i++, k++)
            {
                float a = (q + (float)i / seg) * Mathf.PI / 2f;
                v[k] = new Vector3(sx * (w / 2f - r) + Mathf.Cos(a) * r, cy + sy * (h / 2f - r) + Mathf.Sin(a) * r, z);
                c[k] = col;
            }
        }
        int t = o == 0 ? 0 : n * 3;
        for (int i = 0; i < n; i++) { tri[t + i * 3] = o; tri[t + i * 3 + 1] = o + (i + 1) % n + 1; tri[t + i * 3 + 2] = o + i + 1; }
    }
}
