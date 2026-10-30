using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Builds the Bone Weight Smoother plugin window + starter prefab and bundles
// them into a .vnobj AssetBundle. Run headlessly via:
//   Unity.exe -batchmode -quit -projectPath <proj> -executeMethod BoneSmootherBuild.Build
public static class BoneSmootherBuild
{
    public static void Build()
    {
        const string windowPrefabPath = "Assets/BoneSmootherWindow.prefab";
        const string starterPrefabPath = "Assets/BoneSmootherStarter.prefab";
        const string bundleName = "vnyanbonesmoother";
        const string outDir = "AssetBundles";

        GameObject windowAsset = BuildWindowPrefab(windowPrefabPath);

        // Starter prefab carries the plugin component, pointed at the window.
        // VNyan loads the bundle's addressable "vnyanitem"; root name "VNyanTemp"
        // matches the official SDK output.
        GameObject go = new GameObject("VNyanTemp");
        var plugin = go.AddComponent<VNyanBoneWeightSmoother.BoneWeightSmootherWindow>();
        plugin.windowPrefab = windowAsset;
        GameObject starterAsset = PrefabUtility.SaveAsPrefabAsset(go, starterPrefabPath);
        Object.DestroyImmediate(go);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        AssetBundleBuild abb = new AssetBundleBuild
        {
            assetBundleName = bundleName,
            assetNames = new[] { starterPrefabPath },
            addressableNames = new[] { "vnyanitem" }
        };

        Directory.CreateDirectory(outDir);
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
            outDir, new[] { abb }, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);

        if (manifest == null)
        {
            Debug.LogError("[BoneSmootherBuild] BuildAssetBundles returned null");
            EditorApplication.Exit(2);
            return;
        }

        string built = Path.Combine(outDir, bundleName);
        string final = Path.Combine(outDir, "BoneWeightSmoother.vnobj");
        if (File.Exists(final)) File.Delete(final);
        File.Copy(built, final);
        Debug.Log("[BoneSmootherBuild] wrote " + final);
        EditorApplication.Exit(0);
    }

    // name, label, min, max, whole, initial, valueFormat
    static readonly string[] KEY = { "threshold", "maxbones", "iterations", "radius", "lambda" };
    static readonly string[] LBL = { "Boundary threshold", "Max bones / vertex", "Iterations", "Smooth radius", "Blend (lambda)" };
    static readonly float[] MIN = { 0f, 4f, 1f, 0f, 0f };
    static readonly float[] MAX = { 0.2f, 12f, 30f, 24f, 1f };
    static readonly bool[] WHOLE = { false, true, true, true, false };
    static readonly float[] INIT = { 0.03f, 8f, 4f, 3f, 0.5f };
    static readonly string[] FMT = { "0.000", "0", "0", "0", "0.00" };

    static DefaultControls.Resources _res;

    static GameObject BuildWindowPrefab(string prefabPath)
    {
        _res = new DefaultControls.Resources
        {
            standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
            background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
            inputField = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/InputFieldBackground.psd"),
            knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
            checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd"),
            dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd"),
            mask = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UIMask.psd")
        };

        const float W = 420f;
        const float P = 12f;
        const float contentX = P;
        const float contentW = W - 2f * P;

        GameObject root = new GameObject("BoneSmootherWindow",
            typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform rrt = root.GetComponent<RectTransform>();
        rrt.anchorMin = new Vector2(0.5f, 0.5f);
        rrt.anchorMax = new Vector2(0.5f, 0.5f);
        rrt.pivot = new Vector2(0.5f, 0.5f);
        Image bg = root.GetComponent<Image>();
        bg.sprite = _res.background;
        bg.type = Image.Type.Sliced;
        bg.color = new Color(0.13f, 0.13f, 0.15f, 0.96f);
        root.AddComponent<VNyanBoneWeightSmoother.WindowDrag>();

        float y = 10f;

        MakeText(root.transform, "Title", "Bone Weight Smoother",
            contentX, y, contentW, 22f, 15, TextAnchor.MiddleCenter, FontStyle.Bold);
        y += 28f;

        MakeText(root.transform, "Label_Status", "ready",
            contentX, y, contentW, 18f, 11, TextAnchor.MiddleLeft, FontStyle.Italic);
        y += 26f;

        for (int i = 0; i < KEY.Length; i++)
        {
            MakeText(root.transform, "Lbl_" + KEY[i], LBL[i],
                contentX, y, 140f, 28f, 12, TextAnchor.MiddleLeft, FontStyle.Normal);

            GameObject sl = DefaultControls.CreateSlider(_res);
            sl.name = "Slider_" + KEY[i];
            Slider sc = sl.GetComponent<Slider>();
            sc.minValue = MIN[i];
            sc.maxValue = MAX[i];
            sc.wholeNumbers = WHOLE[i];
            sc.value = INIT[i];
            Place(sl.transform, root.transform, contentX + 146f, y + 6f, contentW - 146f - 56f, 18f);

            MakeText(root.transform, "Value_" + KEY[i], INIT[i].ToString(FMT[i]),
                contentX + contentW - 52f, y, 52f, 28f, 12, TextAnchor.MiddleRight, FontStyle.Normal);

            y += 32f;
        }

        y += 4f;
        MakeToggle(root.transform, "Toggle_auto", "Auto-run on avatar load",
            contentX, y, contentW, 24f);
        y += 28f;

        MakeToggle(root.transform, "Toggle_nonmanifold", "Protect non-manifold edges",
            contentX, y, contentW, 24f);
        y += 30f;

        // ---- mesh-selection block ----
        MakeToggle(root.transform, "Toggle_onlysel", "Only smooth selected meshes",
            contentX, y, contentW, 24f);
        y += 30f;

        const float sgap = 8f;
        float sbw = (contentW - 2f * sgap) / 3f;
        MakeButton(root.transform, "Button_Rescan", "Rescan", contentX, y, sbw, 26f);
        MakeButton(root.transform, "Button_SelAll", "Select All", contentX + (sbw + sgap), y, sbw, 26f);
        MakeButton(root.transform, "Button_SelNone", "Select None", contentX + 2f * (sbw + sgap), y, sbw, 26f);
        y += 30f;

        MakeScroll(root.transform, "MeshScrollView", contentX, y, contentW, 150f);
        y += 150f + 8f;

        const float gap = 8f;
        float bw = (contentW - 2f * gap) / 3f;
        MakeButton(root.transform, "Button_Smooth", "Smooth Now", contentX, y, bw, 30f);
        MakeButton(root.transform, "Button_Reset", "Reset", contentX + (bw + gap), y, bw, 30f);
        MakeButton(root.transform, "Button_Close", "Close", contentX + 2f * (bw + gap), y, bw, 30f);
        y += 30f + P;

        rrt.sizeDelta = new Vector2(W, y);

        GameObject asset = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return asset;
    }

    static RectTransform Place(Transform t, Transform parent, float x, float y, float w, float h)
    {
        RectTransform rt = t as RectTransform ?? t.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, -y);
        return rt;
    }

    static Text MakeText(Transform parent, string name, string text,
        float x, float y, float w, float h, int size, TextAnchor anchor, FontStyle style)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        Text t = go.GetComponent<Text>();
        t.text = text;
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = anchor;
        t.color = Color.white;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        Place(go.transform, parent, x, y, w, h);
        return t;
    }

    static void MakeToggle(Transform parent, string name, string label, float x, float y, float w, float h)
    {
        GameObject go = DefaultControls.CreateToggle(_res);
        go.name = name;
        Place(go.transform, parent, x, y, w, h);
        Transform lbl = go.transform.Find("Label");
        if (lbl != null)
        {
            Text lt = lbl.GetComponent<Text>();
            if (lt != null) { lt.text = label; lt.color = Color.white; lt.fontSize = 12; }
        }
    }

    // Builds a vertical scroll view named <name> with child "Viewport" (RectMask2D)
    // and content "MeshContent" (top-stretch, pivot top). The runtime plugin finds
    // "MeshContent" by name and fills it with one selectable row per skinned mesh.
    static RectTransform MakeScroll(Transform parent, string name, float x, float y, float w, float h)
    {
        GameObject sv = new GameObject(name,
            typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        Image svBg = sv.GetComponent<Image>();
        svBg.sprite = _res.background;
        svBg.type = Image.Type.Sliced;
        svBg.color = new Color(0.08f, 0.08f, 0.10f, 0.92f);
        Place(sv.transform, parent, x, y, w, h);

        GameObject vp = new GameObject("Viewport",
            typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D));
        RectTransform vprt = vp.GetComponent<RectTransform>();
        vprt.SetParent(sv.transform, false);
        vprt.anchorMin = new Vector2(0f, 0f);
        vprt.anchorMax = new Vector2(1f, 1f);
        vprt.pivot = new Vector2(0f, 1f);
        vprt.offsetMin = new Vector2(2f, 2f);
        vprt.offsetMax = new Vector2(-2f, -2f);
        vp.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);

        GameObject content = new GameObject("MeshContent", typeof(RectTransform));
        RectTransform crt = content.GetComponent<RectTransform>();
        crt.SetParent(vp.transform, false);
        crt.anchorMin = new Vector2(0f, 1f);
        crt.anchorMax = new Vector2(1f, 1f);
        crt.pivot = new Vector2(0f, 1f);
        crt.sizeDelta = new Vector2(0f, 0f);
        crt.anchoredPosition = Vector2.zero;

        ScrollRect sr = sv.GetComponent<ScrollRect>();
        sr.viewport = vprt;
        sr.content = crt;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 18f;
        return crt;
    }

    static void MakeButton(Transform parent, string name, string label, float x, float y, float w, float h)
    {
        GameObject go = DefaultControls.CreateButton(_res);
        go.name = name;
        Place(go.transform, parent, x, y, w, h);
        Text bt = go.GetComponentInChildren<Text>(true);
        if (bt != null) { bt.text = label; bt.color = Color.black; bt.fontSize = 13; }
    }
}
