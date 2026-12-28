using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HippoEditor.Psd;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;

/// <summary>
/// 主菜单（拳击菜单）构建器：
/// 1. 读取美术的「菜单界面.psd」，每个顶层图层组拍平导出成一个模块 PNG（+ main_menu_layout.json 记录位置/实体范围/角色）；
/// 2. 按 PSD 摆放生成 Assets/Prefabs/UI/Global/MainMenuPanel.prefab（GUID 不变，Addressables 地址不变）；
/// 3. 登记主菜单音效到 AudioCatalog（UI 区间），并把编号接到模块上。
///
/// 图层组 → 角色：
///   拳击/拳头            → 拳头（跟随鼠标、出拳）
///   开始游戏/继续游戏/加载文件/设置/退出游戏（及细化版同义名）→ 可点击模块
///   其它组（如「球」）    → 装饰，参与堆叠，会跟着往下掉
///   画布大小的散图层     → 背景；其它散图层（如底座「图层 35」）→ 静止地面
/// 入口：Tools/UI/主菜单 PSD/…
/// </summary>
public static class MainMenuPsdBuilder
{
    public const string DefaultPsdPath = @"D:\画\绘画文件\河马概念\UIpsd文件\菜单界面.psd";
    public const string SpriteDir = "Assets/Art/Sprites/UI/MainMenu";
    public const string LayoutPath = SpriteDir + "/main_menu_layout.json";
    public const string SfxDir = "Assets/Audio/SFX/UI/MainMenu";
    public const string PrefabPath = "Assets/Prefabs/UI/Global/MainMenuPanel.prefab";
    /// <summary>存在该文件时，编辑器编译完成后自动执行一次「从 PSD 导出并重建」。</summary>
    public const string RequestFile = "Temp/HippoMainMenuBuild.request";

    private const string PsdPathPrefKey = "Hippo.MainMenu.PsdPath";
    private const string FilePrefix = "MainMenu_";
    private const string LogTag = "[MainMenuPsdBuilder]";
    private const int ProfileStep = 4;

    public const string RoleBackground = "Background";
    public const string RoleGround = "Ground";
    public const string RoleDecor = "Decor";
    public const string RoleButton = "Button";
    public const string RoleFist = "Fist";

    // ------------------------------------------------------------------
    // 数据
    // ------------------------------------------------------------------

    [Serializable]
    public class Layout
    {
        public string psdPath;
        public int width = 2560;
        public int height = 1440;
        public Color32 background = new Color32(255, 255, 255, 255);
        /// <summary>按 PSD 叠放顺序：下 → 上。</summary>
        public List<LayoutLayer> layers = new List<LayoutLayer>();
    }

    [Serializable]
    public class LayoutLayer
    {
        public string name;
        public string file;
        public string role;
        public string action;
        public int x, y, w, h;                  // PS 坐标（y 向下）
        public int bodyX, bodyY, bodyW, bodyH;  // 去杂点后的实体范围
        public string armFile;                  // 拳头：手臂延长条（超宽屏时手臂不露头）
        public int armColumnX;                  // 延长条取样列（相对图层左边）
        public int profileStep;                 // 轮廓采样间隔（像素）
        public int[] profileTop;                // 每列最上沿（相对图片顶边，-1 = 空列）
        public int[] profileBottom;             // 每列最下沿
    }

    private struct SfxDef
    {
        public string File, DisplayName;
        public float Volume;
        public int MaxInstances;
        public SfxDef(string file, string displayName, float volume, int maxInstances)
        {
            File = file; DisplayName = displayName; Volume = volume; MaxInstances = maxInstances;
        }
    }

    private static readonly SfxDef[] SfxDefs =
    {
        new SfxDef("mm_punch_whoosh", "主菜单·出拳挥风", 0.8f, 2),
        new SfxDef("mm_hit_start", "主菜单·击飞「开始新人生」(木牌)", 1f, 2),
        new SfxDef("mm_hit_continue", "主菜单·击飞「继续人生」(木牌+灯)", 1f, 2),
        new SfxDef("mm_hit_load", "主菜单·击飞「加载文件」(纸板)", 1f, 2),
        new SfxDef("mm_hit_settings", "主菜单·击飞「出生设置」(铁牌+齿轮)", 1f, 2),
        new SfxDef("mm_hit_quit", "主菜单·击飞「结束」(空心管)", 1f, 2),
        new SfxDef("mm_land_sign", "主菜单·模块落地", 0.9f, 4),
        new SfxDef("mm_land_ball", "主菜单·球落地", 1f, 2),
        new SfxDef("mm_deny", "主菜单·不可用", 0.8f, 2),
        new SfxDef("mm_hover_tick", "主菜单·悬停", 0.7f, 3),
    };

    private static readonly Dictionary<MainMenuAction, string> HitSfxByAction = new Dictionary<MainMenuAction, string>
    {
        { MainMenuAction.NewGame, "mm_hit_start" },
        { MainMenuAction.Continue, "mm_hit_continue" },
        { MainMenuAction.LoadGame, "mm_hit_load" },
        { MainMenuAction.Settings, "mm_hit_settings" },
        { MainMenuAction.Quit, "mm_hit_quit" },
        { MainMenuAction.Credits, "mm_hit_start" },
    };

    private static readonly string[] FistNames = { "拳击", "拳头", "拳" };

    private static readonly (string[] names, MainMenuAction action)[] ActionNames =
    {
        (new[] { "开始游戏", "开始新游戏", "开始新人生", "新游戏" }, MainMenuAction.NewGame),
        (new[] { "继续游戏", "继续人生" }, MainMenuAction.Continue),
        (new[] { "加载文件", "加载游戏", "读取存档", "读档" }, MainMenuAction.LoadGame),
        (new[] { "设置", "出生设置" }, MainMenuAction.Settings),
        (new[] { "退出游戏", "结束", "退出" }, MainMenuAction.Quit),
        (new[] { "制作人", "制作人员" }, MainMenuAction.Credits),
    };

    // ------------------------------------------------------------------
    // 菜单
    // ------------------------------------------------------------------

    [MenuItem("Tools/UI/主菜单 PSD/从 PSD 导出并重建主菜单")]
    public static void ExportAndBuildMenu()
    {
        ExportAndBuild(true);
    }

    [MenuItem("Tools/UI/主菜单 PSD/用已导出素材重建主菜单")]
    public static void BuildFromLayoutMenu()
    {
        BuildFromLayout(null);
    }

    [MenuItem("Tools/UI/主菜单 PSD/设置 PSD 路径…")]
    public static void ChoosePsdPath()
    {
        string cur = GetPsdPath();
        string dir = File.Exists(cur) ? Path.GetDirectoryName(cur) : "";
        string picked = EditorUtility.OpenFilePanel("选择主菜单 PSD", dir, "psd,psb");
        if (string.IsNullOrEmpty(picked)) return;
        EditorPrefs.SetString(PsdPathPrefKey, picked);
        Debug.Log(LogTag + " PSD 路径已设为: " + picked);
    }

    public static string GetPsdPath()
    {
        return EditorPrefs.GetString(PsdPathPrefKey, DefaultPsdPath);
    }

    // ------------------------------------------------------------------
    // 自动构建（Temp/HippoMainMenuBuild.request）
    // ------------------------------------------------------------------

    [InitializeOnLoadMethod]
    private static void WatchRequest()
    {
        if (!File.Exists(RequestFile)) return;
        EditorApplication.update -= PollRequest;
        EditorApplication.update += PollRequest;
    }

    private static void PollRequest()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;
        EditorApplication.update -= PollRequest;
        if (!File.Exists(RequestFile)) return;
        try { File.Delete(RequestFile); } catch (Exception e) { Debug.LogException(e); }

        try
        {
            Debug.Log(LogTag + " 检测到构建请求，开始自动构建主菜单");
            bool ok = ExportAndBuild(false);
            Debug.Log(LogTag + (ok ? " 自动构建完成" : " 自动构建失败（见上方错误）"));
        }
        catch (Exception e)
        {
            Debug.LogError(LogTag + " 自动构建异常: " + e);
        }
    }

    // ------------------------------------------------------------------
    // 导出 + 构建
    // ------------------------------------------------------------------

    public static bool ExportAndBuild(bool interactive)
    {
        string psd = GetPsdPath();
        Layout layout = null;
        if (File.Exists(psd))
        {
            layout = ExportPsd(psd);
        }
        else if (File.Exists(LayoutPath))
        {
            Debug.LogWarning(LogTag + " 找不到 PSD: " + psd + "，改用已导出的素材重建（可在 Tools/UI/主菜单 PSD/设置 PSD 路径… 指定）");
        }
        else
        {
            string msg = "找不到 PSD: " + psd + "\n也没有已导出的素材 " + LayoutPath;
            Debug.LogError(LogTag + " " + msg);
            if (interactive) EditorUtility.DisplayDialog("主菜单 PSD", msg, "好");
            return false;
        }
        return BuildFromLayout(layout);
    }

    /// <summary>读取 PSD，导出每个顶层组/图层的 PNG 与布局 json。</summary>
    public static Layout ExportPsd(string psdPath)
    {
        var doc = PsdDocument.Load(psdPath);
        var tree = doc.BuildTree();
        EnsureFolder(SpriteDir);

        var layout = new Layout { psdPath = psdPath, width = doc.Width, height = doc.Height };
        var usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();

        for (int i = tree.Children.Count - 1; i >= 0; i--)   // 下 → 上
        {
            var node = tree.Children[i];
            if (node.Hidden) continue;
            var bmp = doc.Flatten(node);
            if (bmp == null) continue;

            var layer = new LayoutLayer
            {
                name = node.Name,
                x = bmp.X, y = bmp.Y, w = bmp.Width, h = bmp.Height,
                bodyX = bmp.BodyX, bodyY = bmp.BodyY, bodyW = bmp.BodyWidth, bodyH = bmp.BodyHeight,
            };
            MainMenuAction action = ClassifyAction(node.Name);
            layer.action = action.ToString();
            layer.role = ClassifyRole(node, bmp, action, doc.Width, doc.Height);

            if (layer.role == RoleBackground)
            {
                Color32 c;
                if (IsUniform(bmp, out c) && bmp.Width >= doc.Width && bmp.Height >= doc.Height)
                {
                    layout.background = c;   // 纯色背景不出图，直接用 Image 颜色铺满全屏
                    layout.layers.Add(layer);
                    continue;
                }
                layout.background = c;
            }

            string file = UniqueFileName(FilePrefix + SafeName(node.Name), usedFiles) + ".png";
            WritePng(bmp, SpriteDir + "/" + file);
            layer.file = file;
            written.Add(SpriteDir + "/" + file);

            if (layer.role == RoleFist)
            {
                layer.armColumnX = Mathf.Clamp(Mathf.RoundToInt(bmp.Width * 0.78f), 0, bmp.Width - 1);
                string armFile = UniqueFileName(FilePrefix + SafeName(node.Name) + "_arm", usedFiles) + ".png";
                WriteColumnStrip(bmp, layer.armColumnX, SpriteDir + "/" + armFile);
                layer.armFile = armFile;
                written.Add(SpriteDir + "/" + armFile);
            }

            if (layer.role == RoleButton || layer.role == RoleDecor || layer.role == RoleGround)
            {
                int[] top, bottom;
                bmp.ComputeProfiles(ProfileStep, out top, out bottom);
                layer.profileStep = ProfileStep;
                layer.profileTop = top;
                layer.profileBottom = bottom;
            }

            layout.layers.Add(layer);
        }

        // 清理旧导出（组改名/删除后留下的 PNG）
        foreach (var f in Directory.GetFiles(SpriteDir, FilePrefix + "*.png"))
        {
            string p = f.Replace('\\', '/');
            if (!written.Contains(p, StringComparer.OrdinalIgnoreCase))
            {
                AssetDatabase.DeleteAsset(p);
                Debug.Log(LogTag + " 删除过期导出: " + p);
            }
        }

        File.WriteAllText(LayoutPath, JsonUtility.ToJson(layout, true), new UTF8Encoding(false));
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var p in written) ConfigureSprite(p);
        AssetDatabase.ImportAsset(LayoutPath, ImportAssetOptions.ForceSynchronousImport);

        var sb = new StringBuilder(LogTag + " 已从 PSD 导出 " + written.Count + " 张图: ");
        foreach (var l in layout.layers) sb.Append(l.name).Append('[').Append(l.role).Append(l.role == RoleButton ? ":" + l.action : "").Append("] ");
        Debug.Log(sb.ToString());
        return layout;
    }

    /// <summary>按布局生成 MainMenuPanel.prefab。layout 为空时读取 main_menu_layout.json。</summary>
    public static bool BuildFromLayout(Layout layout)
    {
        if (layout == null)
        {
            if (!File.Exists(LayoutPath))
            {
                Debug.LogError(LogTag + " 缺少布局文件: " + LayoutPath + "（先执行「从 PSD 导出并重建主菜单」）");
                return false;
            }
            layout = JsonUtility.FromJson<Layout>(File.ReadAllText(LayoutPath));
        }
        if (layout == null || layout.layers == null || layout.layers.Count == 0)
        {
            Debug.LogError(LogTag + " 布局为空");
            return false;
        }

        Dictionary<string, int> sfx = EnsureAudio();
        int Sfx(string key) { return sfx.TryGetValue(key, out int id) ? id : 0; }

        bool prefabExisted = File.Exists(PrefabPath);
        var root = new GameObject("MainMenuPanel", typeof(RectTransform));
        try
        {
            var rootRt = (RectTransform)root.transform;
            Stretch(rootRt);
            var panel = root.AddComponent<MainMenuPanel>();
            var controller = root.AddComponent<PunchMenuController>();

            // 全屏底色（PSD 背景是纯白；舞台等比缩放后两侧/上下的空白也用它填）
            var bg = CreateRect("Background", rootRt);
            Stretch(bg);
            var bgImg = bg.gameObject.AddComponent<Image>();
            bgImg.color = layout.background;
            bgImg.raycastTarget = false;

            // 舞台：与 PSD 画布同尺寸，等比适配屏幕
            var stage = CreateRect("Stage", rootRt);
            stage.anchorMin = stage.anchorMax = stage.pivot = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(layout.width, layout.height);
            stage.gameObject.AddComponent<UIStageFitter>().EditorSetup(new Vector2(layout.width, layout.height));

            var shake = CreateRect("ShakeRoot", stage);
            Stretch(shake);

            var modules = new List<PunchMenuModule>();
            PunchMenuFist fist = null;
            var missing = new List<string>();

            foreach (var layer in layout.layers)   // 下 → 上 = 兄弟顺序
            {
                if (string.IsNullOrEmpty(layer.file)) continue;
                string spritePath = SpriteDir + "/" + layer.file;
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null) { missing.Add(spritePath); continue; }

                var rt = CreateRect(layer.name, shake);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(layer.w, layer.h);
                rt.anchoredPosition = new Vector2(layer.x + layer.w * 0.5f - layout.width * 0.5f,
                                                  layout.height * 0.5f - (layer.y + layer.h * 0.5f));
                var img = rt.gameObject.AddComponent<Image>();
                img.sprite = sprite;
                img.raycastTarget = layer.role == RoleButton;

                // 实体范围：相对自身 pivot（中心），y 向上
                var body = new Rect(
                    layer.bodyX - (layer.x + layer.w * 0.5f),
                    (layer.y + layer.h * 0.5f) - (layer.bodyY + layer.bodyH),
                    layer.bodyW, layer.bodyH);

                MainMenuAction action;
                Enum.TryParse(layer.action, out action);
                short[] pTop = ToShorts(layer.profileTop), pBottom = ToShorts(layer.profileBottom);
                bool isRound = layer.role == RoleDecor && layer.name.Contains("球");

                switch (layer.role)
                {
                    case RoleButton:
                    {
                        var m = rt.gameObject.AddComponent<PunchMenuModule>();
                        string hitKey;
                        if (!HitSfxByAction.TryGetValue(action, out hitKey)) hitKey = "mm_hit_start";
                        m.EditorSetup(PunchMenuModule.ModuleRole.Button, action, body, Sfx(hitKey), Sfx("mm_land_sign"),
                            layer.profileStep, pTop, pBottom, isRound);
                        modules.Add(m);
                        break;
                    }
                    case RoleDecor:
                    {
                        var m = rt.gameObject.AddComponent<PunchMenuModule>();
                        string landKey = isRound ? "mm_land_ball" : "mm_land_sign";
                        m.EditorSetup(PunchMenuModule.ModuleRole.Decor, MainMenuAction.None, body, 0, Sfx(landKey),
                            layer.profileStep, pTop, pBottom, isRound);
                        modules.Add(m);
                        break;
                    }
                    case RoleGround:
                    {
                        // 底座：不动、不可点，只作为最下面模块被打掉后上方模块的落脚点
                        var m = rt.gameObject.AddComponent<PunchMenuModule>();
                        m.EditorSetup(PunchMenuModule.ModuleRole.Ground, MainMenuAction.None, body, 0, 0,
                            layer.profileStep, pTop, pBottom, false);
                        modules.Add(m);
                        break;
                    }
                    case RoleFist:
                    {
                        fist = rt.gameObject.AddComponent<PunchMenuFist>();
                        fist.EditorSetup(body);
                        AddArmExtension(rt, layer);
                        break;
                    }
                }
            }

            if (missing.Count > 0)
                Debug.LogWarning(LogTag + " 以下导出图缺失，已跳过: " + string.Join(", ", missing));

            // 黑屏遮罩（最上层）
            var fade = CreateRect("Fade", rootRt);
            Stretch(fade);
            var fadeImg = fade.gameObject.AddComponent<Image>();
            fadeImg.color = new Color(0f, 0f, 0f, 0f);
            fadeImg.raycastTarget = false;
            fadeImg.enabled = false;

            controller.EditorSetup(stage, shake, fadeImg, fist, modules,
                Sfx("mm_punch_whoosh"), Sfx("mm_deny"), Sfx("mm_hover_tick"));
            panel.EditorSetup(controller);
            stage.localScale = Vector3.one;   // 运行时由 UIStageFitter 按屏幕重算
            stage.sizeDelta = new Vector2(layout.width, layout.height);
            stage.anchoredPosition = Vector2.zero;

            EnsureFolder(Path.GetDirectoryName(PrefabPath).Replace('\\', '/'));
            var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            if (saved == null)
            {
                Debug.LogError(LogTag + " 保存 prefab 失败: " + PrefabPath);
                return false;
            }

            var sb = new StringBuilder(LogTag + " 已生成 " + PrefabPath + "：");
            sb.Append("拳头=").Append(fist != null ? "有" : "无").Append("，模块=");
            foreach (var m in modules)
                sb.Append(m.name).Append('(').Append(m.IsButton ? m.Action.ToString() : m.IsGround ? "底座" : "装饰")
                  .Append(", 击中音=").Append(m.HitSfxId).Append(", 落地音=").Append(m.LandSfxId).Append(") ");
            Debug.Log(sb.ToString());
            if (fist == null) Debug.LogWarning(LogTag + " PSD 里没有找到「拳击」组，菜单将没有拳头");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        if (!prefabExisted) AddressableAutoSetup.Setup();
        AssetDatabase.SaveAssets();
        return true;
    }

    // ------------------------------------------------------------------
    // 音效
    // ------------------------------------------------------------------

    /// <summary>导入设置 + Addressables + AudioCatalog 登记（按资源 GUID 去重，重复执行不会重复登记）。返回 文件名→编号。</summary>
    private static Dictionary<string, int> EnsureAudio()
    {
        var ids = new Dictionary<string, int>();
        EnsureFolder(SfxDir);

        var paths = new Dictionary<string, string>();
        foreach (var def in SfxDefs)
        {
            string path = SfxDir + "/" + def.File + ".wav";
            if (!File.Exists(path))
            {
                Debug.LogWarning(LogTag + " 缺少音效文件: " + path);
                continue;
            }
            paths[def.File] = path;
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer != null)
            {
                var s = importer.defaultSampleSettings;
                bool dirty = !importer.forceToMono || s.loadType != AudioClipLoadType.DecompressOnLoad
                             || s.compressionFormat != AudioCompressionFormat.PCM;
                if (dirty)
                {
                    importer.forceToMono = true;
                    s.loadType = AudioClipLoadType.DecompressOnLoad;
                    s.compressionFormat = AudioCompressionFormat.PCM;
                    importer.defaultSampleSettings = s;
                    importer.SaveAndReimport();
                }
            }
        }

        AddressableAutoSetup.Setup();   // Assets/Audio/SFX → AudioSFX 组（按 GUID 加载需要先是 Addressable）

        var catalog = AssetDatabase.LoadAssetAtPath<AudioCatalog>(AudioCatalogSetup.CatalogPath);
        if (catalog == null)
        {
            Debug.LogWarning(LogTag + " 找不到 " + AudioCatalogSetup.CatalogPath + "，主菜单音效不会播放");
            return ids;
        }
        if (catalog.entries == null) catalog.entries = new List<AudioCatalogEntry>();
        catalog.RebuildIndex();

        bool changed = false;
        foreach (var def in SfxDefs)
        {
            string path;
            if (!paths.TryGetValue(def.File, out path)) continue;
            string guid = AssetDatabase.AssetPathToGUID(path);
            var entry = catalog.entries.FirstOrDefault(e => e != null && e.clip != null && e.clip.AssetGUID == guid);
            if (entry == null)
            {
                int id = catalog.AllocateId(AudioCategory.UI);
                if (id <= 0)
                {
                    Debug.LogError(LogTag + " UI 音效编号区间已满，无法登记: " + def.File);
                    continue;
                }
                entry = new AudioCatalogEntry
                {
                    id = id,
                    displayName = def.DisplayName,
                    category = AudioCategory.UI,
                    clip = new AssetReference(guid),
                    volume = def.Volume,
                    pitch = 1f,
                    preload = true,
                    maxInstances = def.MaxInstances,
                    remark = "主菜单拳击菜单（MainMenuPsdBuilder 自动登记，程序合成的临时音效，可在音频管理器里替换资源）",
                };
                string err;
                if (!catalog.AddEntry(entry, out err))
                {
                    Debug.LogError(LogTag + " 登记音效失败 " + def.File + ": " + err);
                    continue;
                }
                changed = true;
                Debug.Log(LogTag + " 登记音效 " + entry.id + " = " + def.DisplayName);
            }
            ids[def.File] = entry.id;
        }

        if (changed)
        {
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }
        return ids;
    }

    // ------------------------------------------------------------------
    // 工具
    // ------------------------------------------------------------------

    private static MainMenuAction ClassifyAction(string name)
    {
        string n = (name ?? "").Trim();
        foreach (var pair in ActionNames)
            foreach (var key in pair.names)
                if (n == key) return pair.action;
        foreach (var pair in ActionNames)
            foreach (var key in pair.names)
                if (key.Length >= 2 && n.Contains(key)) return pair.action;
        return MainMenuAction.None;
    }

    private static string ClassifyRole(PsdNode node, PsdBitmap bmp, MainMenuAction action, int docW, int docH)
    {
        string n = (node.Name ?? "").Trim();
        if (FistNames.Contains(n)) return RoleFist;
        if (node.IsGroup)
            return action != MainMenuAction.None ? RoleButton : RoleDecor;
        if (bmp.Width >= docW * 0.95f && bmp.Height >= docH * 0.95f) return RoleBackground;
        return RoleGround;
    }

    private static bool IsUniform(PsdBitmap bmp, out Color32 color)
    {
        byte[] p = bmp.Rgba;
        color = new Color32(p[0], p[1], p[2], 255);
        long r = 0, g = 0, b = 0;
        int n = bmp.Width * bmp.Height;
        bool uniform = true;
        for (int i = 0; i < n; i++)
        {
            int k = i * 4;
            r += p[k]; g += p[k + 1]; b += p[k + 2];
            if (uniform && (Math.Abs(p[k] - color.r) > 2 || Math.Abs(p[k + 1] - color.g) > 2 || Math.Abs(p[k + 2] - color.b) > 2 || p[k + 3] < 250))
                uniform = false;
        }
        if (!uniform && n > 0) color = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
        return uniform;
    }

    private static void WritePng(PsdBitmap bmp, string assetPath)
    {
        var tex = new Texture2D(bmp.Width, bmp.Height, TextureFormat.RGBA32, false);
        var px = new Color32[bmp.Width * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
        {
            int src = (bmp.Height - 1 - y) * bmp.Width;   // PSD 自上而下，Texture2D 自下而上
            for (int x = 0; x < bmp.Width; x++)
            {
                int k = (src + x) * 4;
                px[y * bmp.Width + x] = new Color32(bmp.Rgba[k], bmp.Rgba[k + 1], bmp.Rgba[k + 2], bmp.Rgba[k + 3]);
            }
        }
        tex.SetPixels32(px);
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    /// <summary>取手臂某一列复制成 4px 宽的竖条，拉伸后接在手臂右侧。</summary>
    private static void WriteColumnStrip(PsdBitmap bmp, int column, string assetPath)
    {
        const int w = 4;
        var tex = new Texture2D(w, bmp.Height, TextureFormat.RGBA32, false);
        var px = new Color32[w * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
        {
            int k = ((bmp.Height - 1 - y) * bmp.Width + column) * 4;
            var c = new Color32(bmp.Rgba[k], bmp.Rgba[k + 1], bmp.Rgba[k + 2], bmp.Rgba[k + 3]);
            for (int x = 0; x < w; x++) px[y * w + x] = c;
        }
        tex.SetPixels32(px);
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    private static void AddArmExtension(RectTransform fistRt, LayoutLayer layer)
    {
        if (string.IsNullOrEmpty(layer.armFile)) return;
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + "/" + layer.armFile);
        if (sprite == null) return;
        const float length = 2400f;
        var rt = CreateRect("ArmExtension", fistRt);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = new Vector2(length, layer.h);
        rt.anchoredPosition = new Vector2(layer.armColumnX - layer.w * 0.5f, 0f);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
    }

    private static void ConfigureSprite(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.isReadable = true;   // 模块按像素 alpha 判定点击（alphaHitTestMinimumThreshold）需要可读
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.spritePixelsPerUnit = 100;
        importer.maxTextureSize = 4096;
        importer.textureCompression = TextureImporterCompression.Uncompressed;   // 黑白线稿，压缩会糊边
        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.spriteAlignment = (int)SpriteAlignment.Center;
        importer.SetTextureSettings(settings);
        importer.SaveAndReimport();
    }

    private static short[] ToShorts(int[] values)
    {
        if (values == null || values.Length == 0) return null;
        var r = new short[values.Length];
        for (int i = 0; i < values.Length; i++) r[i] = (short)Mathf.Clamp(values[i], -1, short.MaxValue);
        return r;
    }

    private static string SafeName(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in (name ?? "layer").Trim())
            sb.Append(Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c);
        return sb.Length == 0 ? "layer" : sb.ToString();
    }

    private static string UniqueFileName(string baseName, HashSet<string> used)
    {
        string n = baseName;
        int i = 2;
        while (!used.Add(n)) n = baseName + "_" + i++;
        return n;
    }

    private static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static void EnsureFolder(string path)
    {
        path = path.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(path)) return;
        string current = "Assets";
        foreach (var seg in path.Substring("Assets/".Length).Split('/'))
        {
            string next = current + "/" + seg;
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, seg);
            current = next;
        }
    }
}
