// KoreanFontBuilder.cs  (Editor only)
// Menu: RotationCheck > Rebuild Korean Font
// Written with AI assistance (Claude).
//
// Makes static TextMeshPro fonts from Noto Sans KR (SIL Open Font License) holding
// ASCII plus every other character found in Assets/Scripts/**/*.cs. Static, so nothing
// is rasterised on the headset during a session. Run again after editing any text.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

public static class KoreanFontBuilder
{
    const string Dir = "Assets/Fonts";
    public const string FontPath = Dir + "/NotoSansKR-Medium SDF.asset";
    const string BoldPath = Dir + "/NotoSansKR-Bold SDF.asset";

    [MenuItem("RotationCheck/Rebuild Korean Font")]
    public static void Run()
    {
        var chars = new SortedSet<char>();
        for (char c = ' '; c <= '~'; c++) chars.Add(c);
        foreach (var f in Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories))   // Study/ and Dev/ too
            foreach (char c in File.ReadAllText(f))
                if (c > '~' && !char.IsControl(c) && c != '﻿') chars.Add(c);
        string set = new string(chars.ToArray());

        var bold = Make(Dir + "/NotoSansKR-Bold.otf", BoldPath, set);
        var font = Make(Dir + "/NotoSansKR-Medium.otf", FontPath, set);
        if (font == null || bold == null) return;
        font.fontWeightTable[7].regularTypeface = bold;   // <b> uses the real bold face
        EditorUtility.SetDirty(font);

        // Break Korean lines between words, not between syllables.
        var settings = new SerializedObject(TMP_Settings.instance);
        var p = settings.FindProperty("m_UseModernHangulLineBreakingRules");
        if (p != null) { p.boolValue = true; settings.ApplyModifiedPropertiesWithoutUndo(); }

        var game = Object.FindAnyObjectByType<TargetGame>();
        if (game != null) { game.panelFont = font; EditorUtility.SetDirty(game); }
        AssetDatabase.SaveAssets();
        Debug.Log($"[KoreanFont] {set.Length} characters.");
    }

    static TMP_FontAsset Make(string otf, string path, string set)
    {
        var src = AssetDatabase.LoadAssetAtPath<Font>(otf);
        if (src == null) { Debug.LogError("[KoreanFont] Missing " + otf); return null; }
        var fa = TMP_FontAsset.CreateFontAsset(src, 72, 8, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, false);
        if (!fa.TryAddCharacters(set, out string missing))
            Debug.LogWarning($"[KoreanFont] {otf}: not added: {missing}");
        fa.atlasPopulationMode = AtlasPopulationMode.Static;
        fa.name = Path.GetFileNameWithoutExtension(path);
        // Keep the existing asset's GUID so scene references survive a rebuild.
        var old = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
        if (old != null)
        {
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(path))
                if (sub != null && sub != old) Object.DestroyImmediate(sub, true);
            EditorUtility.CopySerialized(fa, old);
            fa = old;
        }
        else AssetDatabase.CreateAsset(fa, path);
        fa.atlasTexture.name = fa.name + " Atlas";
        fa.material.name = fa.name + " Material";
        AssetDatabase.AddObjectToAsset(fa.atlasTexture, fa);
        AssetDatabase.AddObjectToAsset(fa.material, fa);
        EditorUtility.SetDirty(fa);
        return fa;
    }
}
