using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace VNyanBoneWeightSmoother
{
    /// <summary>
    /// VNyan SDK plugin: registers a button in VNyan's Plugins window that opens
    /// a docked settings panel, and smooths choppy bone-weight boundaries on the
    /// loaded avatar. The panel UI is built by BoneSmootherBuild.cs (Editor) and
    /// shipped as a .vnobj AssetBundle; this script wires it up at runtime.
    /// </summary>
    public class BoneWeightSmootherWindow : MonoBehaviour, VNyanInterface.IButtonClickedHandler
    {
        public const string VERSION = "v1.0.1";
        // GitHub repo the update check reads (the check stays quiet while it has no releases)
        public const string REPO = "alienware377/VNyan-Bone-Weight-Smoother";

        public GameObject windowPrefab;

        private GameObject window;
        private Text statusText;

        private SmoothingConfig config = SmoothingConfig.Default;
        private bool autoRun = true;
        private readonly HashSet<int> processed = new HashSet<int>();
        private float nextScan;

        // Mesh selection: when onlySelected is true, only meshes whose renderer name
        // is in selectedMeshes get smoothed. The list is populated at runtime from the
        // loaded avatar's skinned meshes.
        private bool onlySelected;
        private readonly HashSet<string> selectedMeshes = new HashSet<string>();
        private RectTransform meshContent;
        private Toggle onlySelToggle;
        private Font uiFont;

        public void Awake()
        {
            VNyanInterface.VNyanInterface.VNyanUI.registerPluginButton("Bone Weight Smoother", this);
            window = (GameObject)VNyanInterface.VNyanInterface.VNyanUI.instantiateUIPrefab(windowPrefab);
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            LoadSettings();

            if (window != null)
            {
                window.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
                window.SetActive(false);
                WireUI();
                AddWindowChrome();
                SetStatus("Ready. Open an avatar, then Smooth Now.");
                // update badge sits just left of the X; the title moves left to make room for it
                PluginChrome.CheckForUpdate(this, window.GetComponent<RectTransform>(), REPO, VERSION,
                    "[BoneWeightSmoother] ", uiFont, 0f, FitTitleLeftOf);
            }
        }

        private void Update()
        {
            if (autoRun && Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 1.0f;
                RunSmooth(force: false);
            }
        }

        public void pluginButtonClicked()
        {
            if (window != null)
            {
                window.SetActive(!window.activeSelf);
                if (window.activeSelf)
                {
                    window.transform.SetAsLastSibling();
                    RebuildMeshList();
                }
            }
        }

        // ---- UI wiring (controls are located by name within the prefab) ----

        private void WireUI()
        {
            BindSliderFloat("Slider_threshold", "Value_threshold", config.boundaryThreshold,
                v => config.boundaryThreshold = v, "0.000");
            BindSliderInt("Slider_maxbones", "Value_maxbones", config.maxBonesPerVertex,
                v => config.maxBonesPerVertex = v);
            BindSliderInt("Slider_iterations", "Value_iterations", config.iterations,
                v => config.iterations = v);
            BindSliderInt("Slider_radius", "Value_radius", config.smoothRadius,
                v => config.smoothRadius = v);
            BindSliderFloat("Slider_lambda", "Value_lambda", config.lambda,
                v => config.lambda = v, "0.00");

            Toggle tg = Find<Toggle>("Toggle_auto");
            if (tg != null)
            {
                tg.SetIsOnWithoutNotify(autoRun);
                tg.onValueChanged.AddListener(v => autoRun = v);
            }

            Toggle nm = Find<Toggle>("Toggle_nonmanifold");
            if (nm != null)
            {
                nm.SetIsOnWithoutNotify(config.protectNonManifold);
                nm.onValueChanged.AddListener(v => { config.protectNonManifold = v; });
            }

            onlySelToggle = Find<Toggle>("Toggle_onlysel");
            if (onlySelToggle != null)
            {
                onlySelToggle.SetIsOnWithoutNotify(onlySelected);
                onlySelToggle.onValueChanged.AddListener(v => { onlySelected = v; });
            }

            meshContent = Find<RectTransform>("MeshContent");

            BindButton("Button_Rescan", RebuildMeshList);
            BindButton("Button_SelAll", () => { SelectAllMeshes(true); });
            BindButton("Button_SelNone", () => { SelectAllMeshes(false); });

            BindButton("Button_Smooth", () => RunSmooth(true));
            BindButton("Button_Reset", () => { processed.Clear(); SetStatus("Cleared processed list."); });
            BindButton("Button_Close", () => { if (window != null) window.SetActive(false); });

            statusText = Find<Text>("Label_Status");

            RebuildMeshList();
        }

        // One X at the top-right (the same X in all our plugins) replaces the footer Close;
        // Smooth Now and Reset spread over the freed footer space.
        private void AddWindowChrome()
        {
            RectTransform root = window.GetComponent<RectTransform>();
            float w = root.rect.width;

            // The title rect spans the whole top row and would sit under the X: keep the title
            // centred on the window but end its rect 6 px left of the X.
            Text title = Find<Text>("Title");
            if (title != null)
            {
                RectTransform tr = title.rectTransform;
                float half = w - (PluginChrome.XInset + PluginChrome.XSize + 6f) - w * 0.5f;
                tr.sizeDelta = new Vector2(2f * half, tr.sizeDelta.y);
                tr.anchoredPosition = new Vector2(w * 0.5f - half + tr.pivot.x * 2f * half, tr.anchoredPosition.y);
            }

            PluginChrome.EnsureCloseX(root, () => { if (window != null) window.SetActive(false); }, uiFont);
            PluginChrome.HideOtherClose(root, "Button_Close");
        }

        // The update badge covers the right part of the title row, where the centred title
        // glyphs reach: left-align the title in the space left of the badge instead.
        private void FitTitleLeftOf(RectTransform badge)
        {
            Text title = Find<Text>("Title");
            if (title == null || badge == null || window == null) return;
            float w = window.GetComponent<RectTransform>().rect.width;
            float badgeLeft = w + badge.anchoredPosition.x - badge.pivot.x * badge.sizeDelta.x;
            RectTransform tr = title.rectTransform;
            const float left = 12f;
            float width = Mathf.Max(40f, badgeLeft - 6f - left);
            tr.sizeDelta = new Vector2(width, tr.sizeDelta.y);
            tr.anchoredPosition = new Vector2(left + tr.pivot.x * width, tr.anchoredPosition.y);
            title.alignment = TextAnchor.MiddleLeft;
        }

        private void BindSliderFloat(string sliderName, string valueName, float val, Action<float> set, string fmt)
        {
            Slider s = Find<Slider>(sliderName);
            Text t = Find<Text>(valueName);
            if (s == null) return;
            s.wholeNumbers = false;
            s.SetValueWithoutNotify(val);
            if (t != null) t.text = val.ToString(fmt, CultureInfo.InvariantCulture);
            s.onValueChanged.AddListener(v =>
            {
                set(v);
                if (t != null) t.text = v.ToString(fmt, CultureInfo.InvariantCulture);
            });
        }

        private void BindSliderInt(string sliderName, string valueName, int val, Action<int> set)
        {
            Slider s = Find<Slider>(sliderName);
            Text t = Find<Text>(valueName);
            if (s == null) return;
            s.wholeNumbers = true;
            s.SetValueWithoutNotify(val);
            if (t != null) t.text = val.ToString();
            s.onValueChanged.AddListener(v =>
            {
                int iv = Mathf.RoundToInt(v);
                set(iv);
                if (t != null) t.text = iv.ToString();
            });
        }

        private void BindButton(string name, UnityEngine.Events.UnityAction action)
        {
            Button b = Find<Button>(name);
            if (b != null) b.onClick.AddListener(action);
        }

        private T Find<T>(string name) where T : Component
        {
            if (window == null) return null;
            foreach (T c in window.GetComponentsInChildren<T>(true))
                if (c.gameObject.name == name) return c;
            return null;
        }

        // ---- smoothing ----

        private void RunSmooth(bool force)
        {
            var renderers = FindObjectsOfType<SkinnedMeshRenderer>();
            string last = null;
            int eligible = 0;
            foreach (var smr in renderers)
            {
                if (smr == null || smr.sharedMesh == null) continue;

                // Cheap id check first: smr.bones copies the whole Transform[] on every
                // access, which the once-a-second scan must not pay for settled meshes.
                int id = smr.sharedMesh.GetInstanceID();
                if (!force && processed.Contains(id)) continue;

                if (smr.bones == null || smr.bones.Length < 2) continue;

                // Honor the mesh-selection filter.
                if (onlySelected && !selectedMeshes.Contains(smr.name)) continue;
                eligible++;

                SmoothingResult r;
                try { r = BoneWeightSmoother.Smooth(smr, config); }
                catch (Exception e)
                {
                    Debug.LogError($"[BoneWeightSmoother] Failed on '{smr.name}': {e}");
                    processed.Add(id);
                    last = $"Error on {smr.name} (see log).";
                    continue;
                }

                processed.Add(smr.sharedMesh.GetInstanceID());
                processed.Add(id);
                last = r.message;
                Debug.Log($"[BoneWeightSmoother] {r.message}");
            }

            if (last != null) SetStatus(last);
            else if (force)
                SetStatus(onlySelected && eligible == 0
                    ? "No meshes selected: tick one or more in the list."
                    : "No new avatar meshes found.");
        }

        // ---- mesh selection list ----

        private void RebuildMeshList()
        {
            if (meshContent == null) return;

            for (int i = meshContent.childCount - 1; i >= 0; i--)
                Destroy(meshContent.GetChild(i).gameObject);

            var renderers = FindObjectsOfType<SkinnedMeshRenderer>();
            Array.Sort(renderers, (a, b) =>
                string.Compare(a != null ? a.name : "", b != null ? b.name : "",
                    StringComparison.OrdinalIgnoreCase));

            const float rowH = 22f;
            float y = 0f;
            int shown = 0;
            foreach (var smr in renderers)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (smr.bones == null || smr.bones.Length < 2) continue;
                MakeMeshRow(smr.name, y, rowH);
                y += rowH;
                shown++;
            }

            if (shown == 0)
            {
                MakeInfoRow("(no skinned meshes: load an avatar, then Rescan)", y, rowH);
                y += rowH;
            }

            meshContent.sizeDelta = new Vector2(0f, y);
        }

        private void SelectAllMeshes(bool select)
        {
            if (meshContent == null) return;
            var renderers = FindObjectsOfType<SkinnedMeshRenderer>();
            foreach (var smr in renderers)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (smr.bones == null || smr.bones.Length < 2) continue;
                if (select) selectedMeshes.Add(smr.name);
                else selectedMeshes.Remove(smr.name);
            }
            RebuildMeshList();
        }

        private void MakeMeshRow(string meshName, float y, float h)
        {
            GameObject row = NewListRow("MeshRow_" + meshName, y, h);

            Image img = row.GetComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0.001f); // transparent but raycast-able

            Button btn = row.AddComponent<Button>();
            btn.targetGraphic = img;

            Text label = MakeRowText(row.transform, meshName);
            UpdateRowLabel(label, meshName);

            btn.onClick.AddListener(() =>
            {
                if (selectedMeshes.Contains(meshName)) selectedMeshes.Remove(meshName);
                else selectedMeshes.Add(meshName);
                UpdateRowLabel(label, meshName);
            });
        }

        private void MakeInfoRow(string text, float y, float h)
        {
            GameObject row = NewListRow("Info", y, h);
            row.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
            Text t = MakeRowText(row.transform, text);
            t.color = new Color(0.7f, 0.7f, 0.75f, 1f);
        }

        private GameObject NewListRow(string name, float y, float h)
        {
            GameObject row = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            RectTransform rt = row.GetComponent<RectTransform>();
            rt.SetParent(meshContent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.offsetMin = new Vector2(0f, 0f);
            rt.offsetMax = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(0f, -y);
            rt.sizeDelta = new Vector2(0f, h);
            return row;
        }

        private Text MakeRowText(Transform parent, string text)
        {
            GameObject go = new GameObject("Text",
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.offsetMin = new Vector2(6f, 0f);
            rt.offsetMax = new Vector2(-2f, 0f);
            Text t = go.GetComponent<Text>();
            t.text = text;
            t.font = uiFont;
            t.fontSize = 12;
            t.alignment = TextAnchor.MiddleLeft;
            t.color = Color.white;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private void UpdateRowLabel(Text label, string meshName)
        {
            bool sel = selectedMeshes.Contains(meshName);
            label.text = (sel ? "☑ " : "☐ ") + meshName;
            label.color = sel ? new Color(0.7f, 1f, 0.75f, 1f) : new Color(0.8f, 0.85f, 0.95f, 1f);
        }

        private void SetStatus(string msg)
        {
            if (statusText != null) statusText.text = msg;
        }

        // ---- settings persistence (VNyan config file) ----

        private void LoadSettings()
        {
            Dictionary<string, string> s =
                VNyanInterface.VNyanInterface.VNyanSettings.loadSettings("BoneWeightSmoother.cfg");
            if (s == null) return;

            config.boundaryThreshold = GetF(s, "threshold", config.boundaryThreshold);
            config.maxBonesPerVertex = GetI(s, "maxbones", config.maxBonesPerVertex);
            config.iterations = GetI(s, "iterations", config.iterations);
            config.smoothRadius = GetI(s, "radius", config.smoothRadius);
            config.lambda = GetF(s, "lambda", config.lambda);
            if (s.TryGetValue("auto", out string a)) bool.TryParse(a, out autoRun);
            if (s.TryGetValue("protectnm", out string pnm)) { bool b; if (bool.TryParse(pnm, out b)) config.protectNonManifold = b; }
            if (s.TryGetValue("onlysel", out string os)) bool.TryParse(os, out onlySelected);

            selectedMeshes.Clear();
            if (s.TryGetValue("selected", out string sel) && !string.IsNullOrEmpty(sel))
            {
                foreach (string name in sel.Split('|'))
                    if (!string.IsNullOrEmpty(name)) selectedMeshes.Add(name);
            }
        }

        private void OnApplicationQuit() => SaveSettings();

        private void SaveSettings()
        {
            var s = new Dictionary<string, string>
            {
                ["threshold"] = config.boundaryThreshold.ToString(CultureInfo.InvariantCulture),
                ["maxbones"] = config.maxBonesPerVertex.ToString(CultureInfo.InvariantCulture),
                ["iterations"] = config.iterations.ToString(CultureInfo.InvariantCulture),
                ["radius"] = config.smoothRadius.ToString(CultureInfo.InvariantCulture),
                ["lambda"] = config.lambda.ToString(CultureInfo.InvariantCulture),
                ["auto"] = autoRun.ToString(),
                ["protectnm"] = config.protectNonManifold.ToString(),
                ["onlysel"] = onlySelected.ToString(),
                ["selected"] = string.Join("|", new List<string>(selectedMeshes).ToArray())
            };
            VNyanInterface.VNyanInterface.VNyanSettings.saveSettings("BoneWeightSmoother.cfg", s);
        }

        private static float GetF(Dictionary<string, string> s, string k, float def) =>
            s.TryGetValue(k, out string v) &&
            float.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out float r) ? r : def;

        private static int GetI(Dictionary<string, string> s, string k, int def) =>
            s.TryGetValue(k, out string v) &&
            int.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out int r) ? r : def;
    }
}
