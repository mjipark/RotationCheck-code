// InstructionPanel.cs
// Dark rounded panel with TextMeshPro text. Written with AI assistance (Claude).
//   Page   : large panel straight ahead at eye height. Stays still in the room and
//            only follows when the viewer has turned more than followDeg away.
//   Prompt : small panel fixed above the view centre during a session, clear of the
//            target area (targets reach about 18 deg above eye height).

using TMPro;
using UnityEngine;

public class InstructionPanel : MonoBehaviour
{
    const float PageDistance = 1.6f, PromptDistance = 1.5f, PromptBottom = 0.5f, followDeg = 30f;
    // Mesh colours are not gamma-converted in a linear project, hence .linear.
    static readonly Color Back = new Color(0.07f, 0.10f, 0.17f, 1f).linear;

    Transform eye;
    TextMeshPro tmp;
    MeshRenderer back;
    MeshFilter backMesh;
    bool isPage, placed;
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
    public void ShowPage(string text, float width = 2f, bool centred = false) => Show(text, true, width, centred);

    /// <summary>Short prompt above the target area.</summary>
    public void ShowPrompt(string text)
    {
        if (string.IsNullOrEmpty(text)) Hide();
        else Show(text, false, 1.9f, true);
    }

    public void Hide() { shown = ""; gameObject.SetActive(false); placed = false; }

    void Show(string text, bool page, float width, bool centred)
    {
        if (page != isPage) placed = false;
        isPage = page;
        shown = text;
        gameObject.SetActive(true);
        tmp.fontSize = page ? 0.82f : 0.85f;
        tmp.alignment = centred ? TextAlignmentOptions.Center : TextAlignmentOptions.Left;
        tmp.lineSpacing = 0f;
        tmp.paragraphSpacing = page ? 22f : 4f;
        tmp.text = text;
        float pad = page ? 0.09f : 0.06f;
        Vector2 pref = tmp.GetPreferredValues(text, width - 2f * pad, 10f);
        float w = page ? width : Mathf.Min(width, pref.x + 2f * pad + 0.02f), h = pref.y + 2f * pad;
        tmp.rectTransform.sizeDelta = new Vector2(w - 2f * pad, h - 2f * pad);
        Build(backMesh.sharedMesh, w, h, 0.05f);
        if (!page)
        {
            transform.SetParent(eye, false);
            transform.localPosition = new Vector3(0f, PromptBottom + h / 2f, PromptDistance);
            transform.localRotation = Quaternion.LookRotation(transform.localPosition);
        }
        else { transform.SetParent(null, true); Place(); }
    }

    void LateUpdate() { if (isPage) Place(); }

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

    // Rounded rectangle, centred, facing -z.
    static void Build(Mesh m, float w, float h, float r)
    {
        const int seg = 8;
        int n = 4 * (seg + 1);
        var v = new Vector3[n + 1]; var c = new Color[n + 1]; var tri = new int[n * 3];
        c[0] = Back;
        int k = 1;
        for (int q = 0; q < 4; q++)
        {
            float sx = q == 0 || q == 3 ? 1f : -1f, sy = q < 2 ? 1f : -1f;
            for (int i = 0; i <= seg; i++, k++)
            {
                float a = (q + (float)i / seg) * Mathf.PI / 2f;
                v[k] = new Vector3(sx * (w / 2f - r) + Mathf.Cos(a) * r, sy * (h / 2f - r) + Mathf.Sin(a) * r, 0f);
                c[k] = Back;
            }
        }
        for (int i = 0; i < n; i++) { tri[i * 3] = 0; tri[i * 3 + 1] = (i + 1) % n + 1; tri[i * 3 + 2] = i + 1; }
        m.Clear();
        m.vertices = v; m.colors = c; m.triangles = tri;
        m.RecalculateBounds();
    }
}
