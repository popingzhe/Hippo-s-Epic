using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets;

/// <summary>
/// 音频管理器编辑器窗口（Tools → 音频管理器）：
/// 导入素材 / 编号分配 / 波形与片段拖拽 / 时间输入 / 试听 / 复制删除 / 校验 / 保存 / 撤销重做。
/// 直接编辑 Assets/Configs/Audio/AudioCatalog.asset（可撤销）。
/// </summary>
public class AudioCatalogWindow : EditorWindow
{
    private const string CatalogPath = "Assets/Configs/Audio/AudioCatalog.asset";
    private const float WaveHeight = 140f;
    private const float HandleHalfWidth = 4f;

    private static readonly string[] CategoryLabels = { "全部", "BGM", "UI", "交互", "战斗", "对话", "其他" };

    private AudioCatalog catalog;
    private AudioCatalogEntry selected;
    private string search = "";
    private int categoryFilter;      // 0 = 全部，1..6 = AudioCategory + 1
    private Vector2 listScroll;
    private Vector2 detailScroll;
    private readonly List<string> validationMessages = new List<string>();
    private string statusMessage = "";

    private AudioClip waveClip;
    private float[] waveData;

    private readonly AudioPreviewPlayer previewPlayer = new AudioPreviewPlayer();

    private int dragHandle;          // 0 none, 1 start, 2 end

    [MenuItem("Tools/音频管理器")]
    public static void Open()
    {
        AudioCatalogWindow window = GetWindow<AudioCatalogWindow>("音频管理器");
        window.minSize = new Vector2(940, 560);
        window.Show();
    }

    private void OnEnable()
    {
        LoadCatalog();
        EditorApplication.update += OnEditorUpdate;
    }

    private void OnDisable()
    {
        EditorApplication.update -= OnEditorUpdate;
        StopPreview();
    }

    private void OnDestroy()
    {
        previewPlayer.Dispose();
    }

    private void OnEditorUpdate()
    {
        previewPlayer.Tick();
    }

    private void LoadCatalog()
    {
        catalog = AssetDatabase.LoadAssetAtPath<AudioCatalog>(CatalogPath);
        if (catalog == null)
        {
            Directory.CreateDirectory("Assets/Configs/Audio");
            catalog = CreateInstance<AudioCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
            AssetDatabase.SaveAssets();
            statusMessage = "已创建 " + CatalogPath;
        }
        catalog.RebuildIndex();
        selected = null;
        waveClip = null;
        waveData = null;
    }

    // ------------------------------------------------------------------
    // GUI
    // ------------------------------------------------------------------

    private void OnGUI()
    {
        if (catalog == null) LoadCatalog();

        DrawToolbar();
        EditorGUILayout.BeginHorizontal();
        DrawList();
        DrawDetail();
        EditorGUILayout.EndHorizontal();

        if (!string.IsNullOrEmpty(statusMessage))
            EditorGUILayout.LabelField(statusMessage, EditorStyles.miniLabel);

        if (validationMessages.Count > 0)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"校验：{validationMessages.Count} 项", EditorStyles.boldLabel);
            for (int i = 0; i < validationMessages.Count && i < 30; i++)
                EditorGUILayout.LabelField(" • " + validationMessages[i], EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }
    }

    private void DrawToolbar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

        if (GUILayout.Button("新增配置", EditorStyles.toolbarButton, GUILayout.Width(64))) AddEntry();
        if (GUILayout.Button("导入素材", EditorStyles.toolbarButton, GUILayout.Width(64))) ImportSingle();
        if (GUILayout.Button("批量导入", EditorStyles.toolbarButton, GUILayout.Width(64))) ImportFolder();
        if (GUILayout.Button("检查错误", EditorStyles.toolbarButton, GUILayout.Width(64))) ValidateAll();

        GUILayout.Space(8);
        search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.Width(200));

        GUILayout.FlexibleSpace();

        if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(50))) SaveCatalog();
        if (GUILayout.Button("撤销", EditorStyles.toolbarButton, GUILayout.Width(50)))
        {
            Undo.PerformUndo();
            AfterUndoRedo();
        }
        if (GUILayout.Button("重做", EditorStyles.toolbarButton, GUILayout.Width(50)))
        {
            Undo.PerformRedo();
            AfterUndoRedo();
        }

        EditorGUILayout.EndHorizontal();
    }

    private void DrawList()
    {
        EditorGUILayout.BeginVertical(GUILayout.Width(270));

        int newFilter = EditorGUILayout.Popup("分类", categoryFilter, CategoryLabels);
        if (newFilter != categoryFilter)
        {
            categoryFilter = newFilter;
            listScroll = Vector2.zero;
        }

        listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.ExpandHeight(true));
        List<AudioCatalogEntry> list = FilteredEntries();
        if (list.Count == 0)
            EditorGUILayout.LabelField("（无条目）", EditorStyles.miniLabel);

        foreach (AudioCatalogEntry entry in list)
        {
            bool isSelected = entry == selected;
            string label = $"{entry.id}  {entry.displayName}";
            if (GUILayout.Toggle(isSelected, label, "Button") && !isSelected)
                SelectEntry(entry);
        }
        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    private List<AudioCatalogEntry> FilteredEntries()
    {
        List<AudioCatalogEntry> list = new List<AudioCatalogEntry>();
        if (catalog.entries == null) return list;

        string q = search == null ? "" : search.Trim().ToLowerInvariant();
        foreach (AudioCatalogEntry e in catalog.entries)
        {
            if (e == null) continue;
            if (categoryFilter > 0 && (int)e.category != categoryFilter - 1) continue;
            if (q.Length > 0)
            {
                bool hit = e.id.ToString().Contains(q)
                           || (!string.IsNullOrEmpty(e.displayName) && e.displayName.ToLowerInvariant().Contains(q));
                if (!hit) continue;
            }
            list.Add(e);
        }
        return list;
    }

    private void SelectEntry(AudioCatalogEntry entry)
    {
        selected = entry;
        dragHandle = 0;
        waveClip = null;
        waveData = null;
        validationMessages.Clear();
        StopPreview();
    }

    private void DrawDetail()
    {
        EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
        if (selected == null)
        {
            EditorGUILayout.HelpBox("选择左侧条目，或点「新增配置」开始。", MessageType.Info);
            EditorGUILayout.EndVertical();
            return;
        }

        detailScroll = EditorGUILayout.BeginScrollView(detailScroll);

        DrawIdentityFields();
        DrawWaveAndSegment();
        DrawPlaybackFields();
        DrawActions();

        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    private void DrawIdentityFields()
    {
        EditorGUI.BeginChangeCheck();
        int newId = EditorGUILayout.IntField("编号", selected.id);
        if (EditorGUI.EndChangeCheck())
        {
            int oldId = selected.id;
            if (!catalog.CanSetEntryId(selected, newId, out string idError))
            {
                statusMessage = "改号失败：" + idError;
            }
            else if (newId != oldId && ConfirmReferencesBeforeRetire(oldId, "改号"))
            {
                Record("修改编号");
                catalog.TrySetEntryId(selected, newId, out _);
                EditorUtility.SetDirty(catalog);
                statusMessage = $"编号 {oldId} → {newId}（旧号 {oldId} 已退役，不再自动复用）";
            }
        }

        EditorGUI.BeginChangeCheck();
        string newName = EditorGUILayout.TextField("名称", selected.displayName);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改名称");
            selected.displayName = newName;
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        AudioCategory newCategory = (AudioCategory)EditorGUILayout.EnumPopup("分类", selected.category);
        if (EditorGUI.EndChangeCheck())
        {
            if (catalog.CanSetEntryCategory(selected, newCategory, out _))
            {
                Record("修改分类");
                selected.category = newCategory;
                EditorUtility.SetDirty(catalog);
            }
            else
            {
                // 编号不在新分类区间：一次操作同时换分类 + 该区间合法编号（旧号退役，可撤销）
                int moveId = catalog.AllocateId(newCategory);
                if (moveId <= 0)
                {
                    statusMessage = "改分类失败：新分类区间没有可用编号";
                }
                else
                {
                    int oldId = selected.id;
                    if (ConfirmReferencesBeforeRetire(oldId, "改分类"))
                    {
                        Record("修改分类并改号");
                        if (catalog.TryMoveEntry(selected, newCategory, moveId, out string moveError))
                        {
                            statusMessage = $"已改分类 {oldId} → {moveId}（旧号 {oldId} 已退役）";
                            EditorUtility.SetDirty(catalog);
                        }
                        else
                        {
                            statusMessage = "改分类失败：" + moveError;
                        }
                    }
                }
            }
        }

        AudioClip currentClip = selected.clip != null ? selected.clip.editorAsset as AudioClip : null;
        EditorGUI.BeginChangeCheck();
        AudioClip newClip = (AudioClip)EditorGUILayout.ObjectField("音频资源", currentClip, typeof(AudioClip), false);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改音频资源");
            if (newClip == null)
            {
                selected.clip = null;
            }
            else
            {
                string path = AssetDatabase.GetAssetPath(newClip);
                selected.clip = new AssetReference(AssetDatabase.AssetPathToGUID(path));
            }
            waveClip = null;
            waveData = null;
            EditorUtility.SetDirty(catalog);
        }
    }

    // ------------------------------------------------------------------
    // 波形 + 片段
    // ------------------------------------------------------------------

    private void DrawWaveAndSegment()
    {
        AudioClip clip = selected.clip != null ? selected.clip.editorAsset as AudioClip : null;

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("波形与片段（拖动两条黄线调整开始/结束）", EditorStyles.boldLabel);

        Rect rect = GUILayoutUtility.GetRect(10, WaveHeight, GUILayout.ExpandWidth(true));
        DrawWaveform(rect, clip);

        if (clip == null) return;

        float duration = clip.length;

        EditorGUI.BeginChangeCheck();
        float newStart = EditorGUILayout.FloatField("开始时间 (s)", selected.startTime);
        if (EditorGUI.EndChangeCheck()) SetStartTime(newStart, duration);

        EditorGUI.BeginChangeCheck();
        float newEnd = EditorGUILayout.FloatField("结束时间 (s，0=到结尾)", selected.endTime);
        if (EditorGUI.EndChangeCheck()) SetEndTime(newEnd, duration);

        EditorGUILayout.LabelField($"资源实际时长 {duration:0.###}s；当前选中 {(EffectiveEnd(duration) - selected.startTime):0.###}s");
    }

    private float EffectiveEnd(float duration)
    {
        return selected.endTime > 0f ? Mathf.Min(selected.endTime, duration) : duration;
    }

    private void SetStartTime(float value, float duration)
    {
        if (duration <= 0f) return;
        Record("修改开始时间");
        selected.startTime = Mathf.Clamp(value, 0f, Mathf.Max(0f, EffectiveEnd(duration) - 0.005f));
        EditorUtility.SetDirty(catalog);
    }

    private void SetEndTime(float value, float duration)
    {
        if (duration <= 0f) return;
        Record("修改结束时间");
        if (value <= 0f) selected.endTime = 0f;
        else selected.endTime = Mathf.Clamp(value, Mathf.Min(selected.startTime + 0.005f, duration), duration);
        EditorUtility.SetDirty(catalog);
    }

    private void DrawWaveform(Rect rect, AudioClip clip)
    {
        EditorGUI.DrawRect(rect, new Color(0.13f, 0.13f, 0.13f, 1f));

        if (clip == null)
        {
            GUI.Label(new Rect(rect.x + 8, rect.y + 4, rect.width - 16, 20), "未指定音频资源", EditorStyles.whiteMiniLabel);
            return;
        }

        EnsureWaveData(clip);

        if (waveData == null || waveData.Length < 2)
        {
            GUI.Label(new Rect(rect.x + 8, rect.y + 4, rect.width - 16, 20),
                "无法读取波形（GetMinMaxData 返回空）", EditorStyles.whiteMiniLabel);
            return;
        }

        float duration = clip.length;
        if (duration <= 0f) return;

        int channels = Mathf.Max(1, clip.channels);
        int pairs = AudioWaveformUtil.GetBucketCount(waveData, channels);
        if (pairs <= 0) return;

        float midY = rect.y + rect.height * 0.5f;
        float half = rect.height * 0.5f - 2f;

        for (int i = 0; i < pairs; i++)
        {
            // AudioUtil.GetMinMaxData 布局：每声道每桶 [最大值, 最小值]，声道交错
            if (!AudioWaveformUtil.TryGetBucketRange(waveData, channels, i, out float mn, out float mx)) continue;
            mn = Mathf.Clamp(mn, -1f, 1f);
            mx = Mathf.Clamp(mx, -1f, 1f);
            float x = rect.x + rect.width * i / pairs;
            float yTop = midY - mx * half;
            float yBottom = midY - mn * half;
            EditorGUI.DrawRect(new Rect(x, yTop, Mathf.Max(1f, rect.width / pairs), Mathf.Max(1f, yBottom - yTop)),
                new Color(0.55f, 0.8f, 1f));
        }

        float startT = Mathf.Clamp(selected.startTime, 0f, duration);
        float endT = Mathf.Clamp(EffectiveEnd(duration), 0f, duration);
        float x0 = rect.x + rect.width * (startT / duration);
        float x1 = rect.x + rect.width * (endT / duration);

        if (x0 > rect.x)
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, x0 - rect.x, rect.height), new Color(0f, 0f, 0f, 0.5f));
        if (x1 < rect.xMax)
            EditorGUI.DrawRect(new Rect(x1, rect.y, rect.xMax - x1, rect.height), new Color(0f, 0f, 0f, 0.5f));

        EditorGUI.DrawRect(new Rect(x0 - HandleHalfWidth, rect.y, HandleHalfWidth * 2, rect.height), new Color(1f, 0.82f, 0.2f));
        EditorGUI.DrawRect(new Rect(x1 - HandleHalfWidth, rect.y, HandleHalfWidth * 2, rect.height), new Color(1f, 0.82f, 0.2f));

        HandleWaveDrag(rect, duration, x0, x1);
    }

    private void HandleWaveDrag(Rect rect, float duration, float xStart, float xEnd)
    {
        Event evt = Event.current;
        if (evt == null) return;

        if (evt.type == EventType.MouseDown && evt.button == 0 && rect.Contains(evt.mousePosition))
        {
            float d0 = Mathf.Abs(evt.mousePosition.x - xStart);
            float d1 = Mathf.Abs(evt.mousePosition.x - xEnd);
            if (d0 <= HandleHalfWidth + 3 && d0 <= d1) dragHandle = 1;
            else if (d1 <= HandleHalfWidth + 3) dragHandle = 2;
            else dragHandle = 0;

            if (dragHandle != 0)
            {
                evt.Use();
                return;
            }
        }

        if (evt.type == EventType.MouseDrag && dragHandle != 0)
        {
            float t = Mathf.Clamp01((evt.mousePosition.x - rect.x) / rect.width) * duration;
            if (dragHandle == 1) SetStartTime(t, duration);
            else SetEndTime(t, duration);
            evt.Use();
            return;
        }

        if (evt.type == EventType.MouseUp)
            dragHandle = 0;
    }

    private void EnsureWaveData(AudioClip clip)
    {
        if (waveClip == clip && waveData != null) return;
        waveClip = clip;
        waveData = null;

        string path = AssetDatabase.GetAssetPath(clip);
        AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
        if (importer != null) waveData = AudioUtilReflect.GetMinMaxData(importer);
    }

    // ------------------------------------------------------------------
    // 播放参数 / 试听
    // ------------------------------------------------------------------

    private void DrawPlaybackFields()
    {
        EditorGUI.BeginChangeCheck();
        float volume = EditorGUILayout.Slider("音量", selected.volume, 0f, 1f);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改音量");
            selected.volume = volume;
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        float pitch = EditorGUILayout.FloatField("音调", selected.pitch);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改音调");
            selected.pitch = Mathf.Max(0.01f, pitch);
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        bool loop = EditorGUILayout.Toggle("循环", selected.loop);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改循环");
            selected.loop = loop;
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        bool preload = EditorGUILayout.Toggle("预加载（常驻）", selected.preload);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改预加载");
            selected.preload = preload;
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        int maxInstances = EditorGUILayout.IntField("最大并发数", selected.maxInstances);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改最大并发数");
            selected.maxInstances = Mathf.Max(1, maxInstances);
            EditorUtility.SetDirty(catalog);
        }

        EditorGUI.BeginChangeCheck();
        string remark = EditorGUILayout.TextField("备注", selected.remark);
        if (EditorGUI.EndChangeCheck())
        {
            Record("修改备注");
            selected.remark = remark;
            EditorUtility.SetDirty(catalog);
        }
    }

    private void DrawActions()
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginHorizontal();

        if (GUILayout.Button("试听")) StartPreview(false);
        if (GUILayout.Button("循环试听")) StartPreview(true);
        if (GUILayout.Button("停止试听")) StopPreview();

        GUILayout.FlexibleSpace();

        if (GUILayout.Button("重置片段")) ResetSegment();

        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("复制配置")) DuplicateSelected();
        if (GUILayout.Button("删除配置")) DeleteSelected();
        EditorGUILayout.EndHorizontal();

        if (previewPlayer.IsPlaying)
            EditorGUILayout.LabelField("试听中…（音量/音调/片段/循环与运行时一致）", EditorStyles.miniLabel);
    }

    private void ResetSegment()
    {
        Record("重置片段");
        selected.startTime = 0f;
        selected.endTime = 0f;
        EditorUtility.SetDirty(catalog);
    }

    private void StartPreview(bool loop)
    {
        AudioClip clip = selected.clip != null ? selected.clip.editorAsset as AudioClip : null;
        if (clip == null)
        {
            statusMessage = "试听失败：未指定音频资源";
            return;
        }

        // 与运行时同一套片段规则
        if (!AudioManager.TryResolveSegmentSamples(clip, selected.startTime, selected.endTime,
                out int startSample, out int endSample))
        {
            statusMessage = "试听失败：片段非法";
            return;
        }

        // 与运行时同规则：实际音量、音调、片段内循环
        previewPlayer.Play(clip, startSample, endSample, selected.volume, selected.pitch, loop);
        statusMessage = loop ? "循环试听中" : "试听中";
    }

    private void StopPreview()
    {
        previewPlayer.Stop();
    }

    // ------------------------------------------------------------------
    // 增删 / 导入 / 校验 / 保存 / 撤销
    // ------------------------------------------------------------------

    private void Record(string action)
    {
        Undo.RecordObject(catalog, action);
    }

    private AudioCategory CurrentCategory()
    {
        return categoryFilter > 0 ? (AudioCategory)(categoryFilter - 1) : AudioCategory.Other;
    }

    private void AddEntry()
    {
        AudioCategory category = CurrentCategory();
        int id = catalog.AllocateId(category);
        if (id <= 0)
        {
            statusMessage = $"{category} 编号区间已用完";
            return;
        }

        Record("新增音频配置");
        AudioCatalogEntry entry = new AudioCatalogEntry
        {
            id = id,
            displayName = "新音频",
            category = category
        };
        if (!catalog.AddEntry(entry, out string addError))
        {
            statusMessage = "新增失败：" + addError;
            return;
        }
        EditorUtility.SetDirty(catalog);
        SelectEntry(entry);
        statusMessage = $"已新增 {id}";
    }

    private void DuplicateSelected()
    {
        if (selected == null) return;
        int id = catalog.AllocateId(selected.category);
        if (id <= 0)
        {
            statusMessage = "编号区间已用完，无法复制";
            return;
        }

        Record("复制音频配置");
        AudioCatalogEntry copy = new AudioCatalogEntry
        {
            id = id,
            displayName = selected.displayName + " 副本",
            category = selected.category,
            clip = selected.clip != null && !string.IsNullOrEmpty(selected.clip.AssetGUID)
                ? new AssetReference(selected.clip.AssetGUID)
                : null,
            volume = selected.volume,
            pitch = selected.pitch,
            startTime = selected.startTime,
            endTime = selected.endTime,
            loop = selected.loop,
            preload = selected.preload,
            maxInstances = selected.maxInstances,
            remark = selected.remark
        };
        if (!catalog.AddEntry(copy, out string copyError))
        {
            statusMessage = "复制失败：" + copyError;
            return;
        }
        EditorUtility.SetDirty(catalog);
        SelectEntry(copy);
    }

    private void DeleteSelected()
    {
        if (selected == null) return;
        int id = selected.id;
        if (!ConfirmReferencesBeforeRetire(id, "删除")) return;
        Record("删除音频配置");
        AudioCatalogEntry entry = selected;
        selected = null;
        catalog.RemoveEntry(entry);
        catalog.RebuildIndex();
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        statusMessage = $"已删除 {id}（编号进入 retiredIds，不再自动复用）";
    }

    /// <summary>改号/删除前的业务引用检查：有引用时弹确认框，取消则不动。</summary>
    private bool ConfirmReferencesBeforeRetire(int id, string action)
    {
        List<string> refs = AudioReferenceCheck.FindReferences(id);
        if (refs.Count == 0) return true;

        var lines = new List<string>();
        for (int i = 0; i < refs.Count && i < 8; i++) lines.Add(" • " + refs[i]);
        string msg = $"编号 {id} 仍有 {refs.Count} 处业务引用：\n{string.Join("\n", lines)}\n\n{action}后这些引用会失效，是否继续？";
        bool ok = EditorUtility.DisplayDialog($"{action}编号 {id}", msg, "继续", "取消");
        if (!ok) statusMessage = $"{action}已取消：编号 {id} 仍有 {refs.Count} 处业务引用";
        return ok;
    }

    private void SaveCatalog()
    {
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        statusMessage = "已保存 " + CatalogPath;
    }

    private void AfterUndoRedo()
    {
        catalog.RebuildIndex();
        if (selected != null && !catalog.entries.Contains(selected)) selected = null;
        waveClip = null;
        waveData = null;
    }

    private void ValidateAll()
    {
        validationMessages.Clear();
        HashSet<int> seen = new HashSet<int>();

        foreach (AudioCatalogEntry e in catalog.entries)
        {
            if (e == null) continue;

            if (e.id <= 0) validationMessages.Add($"编号非法: {e.id}");
            if (!seen.Add(e.id)) validationMessages.Add($"编号重复: {e.id}");
            if (string.IsNullOrEmpty(e.displayName)) validationMessages.Add($"{e.id}: 名称为空");

            if (e.clip == null)
            {
                validationMessages.Add($"{e.id}: 未指定音频资源");
                continue;
            }
            if (!e.clip.RuntimeKeyIsValid())
            {
                validationMessages.Add($"{e.id}: AssetReference 无效");
                continue;
            }

            AudioClip clip = e.clip.editorAsset as AudioClip;
            if (clip == null)
            {
                validationMessages.Add($"{e.id}: 音频资源丢失");
                continue;
            }

            if (!AudioManager.TryResolveSegmentSamples(clip, e.startTime, e.endTime, out int segStart, out int segEnd))
            {
                validationMessages.Add($"{e.id}: 片段非法（{e.startTime:0.###}s ~ {e.endTime:0.###}s，资源时长 {clip.length:0.###}s）");
            }
            else
            {
                double segSeconds = (segEnd - segStart) / ((double)clip.frequency * Mathf.Max(0.01f, e.pitch));
                if (AudioManager.ShouldUseSimpleLoop(e.loop, segSeconds))
                {
                    AudioImporter imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
                    if (imp != null)
                    {
                        AudioImporterSampleSettings sampleSettings = imp.defaultSampleSettings;
                        if (sampleSettings.loadType == AudioClipLoadType.Streaming)
                            validationMessages.Add(
                                $"{e.id}: 极短循环（{segSeconds * 1000:0}ms）依赖 AudioClip.GetData，AudioImporter=Streaming 不支持读取 PCM，请改 DecompressOnLoad");
                    }
                }
            }

            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings != null && settings.FindAssetEntry(e.clip.AssetGUID) == null)
                validationMessages.Add($"{e.id}: 资源未加入 Addressables");
        }

        AddCommonAudioLoopWarnings();

        if (validationMessages.Count == 0) statusMessage = "检查通过：没有发现配置错误";
        else statusMessage = $"检查完成：{validationMessages.Count} 项问题";
    }

    /// <summary>通用事件音效（CommonAudioConfig）指向循环素材时提示：通用音效一律按单次播放，忽略素材 loop。</summary>
    private void AddCommonAudioLoopWarnings()
    {
        CommonAudioConfig cfg = AssetDatabase.LoadAssetAtPath<CommonAudioConfig>(AudioReferenceCheck.CommonAudioConfigPath);
        if (cfg == null) return;

        foreach (CommonAudioEvent evt in (CommonAudioEvent[])System.Enum.GetValues(typeof(CommonAudioEvent)))
        {
            int id = cfg.Get(evt);
            if (id <= 0) continue;

            AudioCatalogEntry entry = catalog.Find(id);
            if (entry != null && entry.loop)
                validationMessages.Add($"通用事件 {evt} 指向 {id}（loop=true）：通用音效按单次播放（忽略 loop），建议改用非循环素材");
        }
    }

    // ------------------------------------------------------------------
    // 导入
    // ------------------------------------------------------------------

    private void ImportSingle()
    {
        string file = EditorUtility.OpenFilePanelWithFilters("选择音频素材", "",
            new[] { "音频文件", "wav,ogg,mp3,aiff,aif,flac", "所有文件", "*" });
        if (!string.IsNullOrEmpty(file)) ImportFiles(new List<string> { file });
    }

    private void ImportFolder()
    {
        string dir = EditorUtility.OpenFolderPanel("选择音频文件夹", "", "");
        if (string.IsNullOrEmpty(dir)) return;

        List<string> files = new List<string>();
        foreach (string f in Directory.GetFiles(dir))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext == ".wav" || ext == ".ogg" || ext == ".mp3" || ext == ".aiff" || ext == ".aif" || ext == ".flac")
                files.Add(f);
        }
        if (files.Count == 0)
        {
            statusMessage = "该文件夹没有可导入的音频文件";
            return;
        }
        ImportFiles(files);
    }

    private void ImportFiles(List<string> files)
    {
        if (files == null || files.Count == 0) return;

        AudioCategory category = CurrentCategory();
        string subDir = GetAudioSubDir(category);
        Directory.CreateDirectory(subDir);

        Record("导入音频素材");
        int created = 0;
        List<string> conflicts = new List<string>();

        foreach (string file in files)
        {
            string fileName = Path.GetFileName(file);
            string dest = subDir + "/" + fileName;
            if (File.Exists(dest))
            {
                conflicts.Add(fileName);      // 同名冲突：明确提示，不静默复用旧素材
                continue;
            }
            File.Copy(file, dest);

            AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceUpdate);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(dest);
            if (clip == null)
            {
                statusMessage = $"无法作为 AudioClip 导入: {fileName}";
                continue;
            }

            int id = catalog.AllocateId(category);
            if (id <= 0)
            {
                statusMessage = $"{category} 编号区间已用完";
                break;
            }

            string guid = AssetDatabase.AssetPathToGUID(dest);
            AudioCatalogEntry entry = new AudioCatalogEntry
            {
                id = id,
                displayName = Path.GetFileNameWithoutExtension(dest),
                category = category,
                clip = new AssetReference(guid)
            };
            catalog.AddEntry(entry);          // 同步索引：同批下一个文件不会再拿到同一个编号
            RegisterAddressable(guid, dest, category);
            created++;
        }

        catalog.RebuildIndex();
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        statusMessage = conflicts.Count > 0
            ? $"导入完成：{created} 条；同名已存在跳过 {conflicts.Count} 个：{string.Join("、", conflicts)}"
            : $"导入完成：{created} 条";
    }

    /// <summary>按分类落到对应素材目录（UI/交互/战斗各归其位，不再全部丢 Other）。</summary>
    private static string GetAudioSubDir(AudioCategory category)
    {
        switch (category)
        {
            case AudioCategory.BGM: return "Assets/Audio/BGM";
            case AudioCategory.Dialog: return "Assets/Audio/Dialog";
            case AudioCategory.UI: return "Assets/Audio/SFX/UI";
            case AudioCategory.Interaction: return "Assets/Audio/SFX/Interaction";
            case AudioCategory.Battle: return "Assets/Audio/SFX/Battle";
            default: return "Assets/Audio/SFX/Other";
        }
    }

    private static void RegisterAddressable(string guid, string assetPath, AudioCategory category)
    {
        AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null) return;

        string groupName = category == AudioCategory.BGM ? "AudioBGM"
            : category == AudioCategory.Dialog ? "AudioDialog"
            : "AudioSFX";
        AddressableAssetGroup group = settings.FindGroup(groupName) ?? settings.DefaultGroup;
        AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group);
        entry.address = assetPath;
    }
}
