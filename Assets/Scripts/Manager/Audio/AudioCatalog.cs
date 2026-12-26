using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;

/// <summary>音频分类（仅用于管理、搜索与编辑器展示；播放行为以配置字段为准）。</summary>
public enum AudioCategory
{
    BGM = 0,
    UI = 1,
    Interaction = 2,
    Battle = 3,
    Dialog = 4,
    Other = 5,
}

/// <summary>音频资源库中的一条配置。编号全局唯一，正整数。</summary>
[Serializable]
public class AudioCatalogEntry
{
    public int id;
    public string displayName;
    public AudioCategory category = AudioCategory.Other;
    public AssetReference clip;
    [Range(0f, 1f)] public float volume = 1f;
    public float pitch = 1f;
    [Tooltip("开始时间（秒）")]
    public float startTime = 0f;
    [Tooltip("结束时间（秒）；0 表示原始结尾")]
    public float endTime = 0f;
    public bool loop = false;
    public bool preload = false;
    [Tooltip("同一音效最大并发数")]
    public int maxInstances = 1;
    public string remark;
}

/// <summary>全局音频资源库。同一资源可被多个编号引用（不同片段 / 音量 / 音调）。</summary>
[CreateAssetMenu(menuName = "Hippo/Audio/Audio Catalog", fileName = "AudioCatalog")]
public class AudioCatalog : ScriptableObject
{
    public List<AudioCatalogEntry> entries = new List<AudioCatalogEntry>();

    /// <summary>已删除条目留下的编号：不再自动复用，避免旧配置指向新素材。</summary>
    public List<int> retiredIds = new List<int>();

    private Dictionary<int, AudioCatalogEntry> _byId;

    public static int GetIdRangeMin(AudioCategory category)
    {
        switch (category)
        {
            case AudioCategory.BGM: return 10001;
            case AudioCategory.UI: return 20001;
            case AudioCategory.Interaction: return 30001;
            case AudioCategory.Battle: return 40001;
            case AudioCategory.Dialog: return 50001;
            default: return 60001;
        }
    }

    /// <summary>区间上限按文档：10001–19999 / 20001–29999 / … / 60001–69999。</summary>
    public static int GetIdRangeMax(AudioCategory category) => GetIdRangeMin(category) + 9998;

    /// <summary>
    /// 新增一条配置并同步编号索引（批量添加时保证下一次 AllocateId 不会拿到重复号）。
    /// 校验：编号必须 > 0、在所属分类区间内、未退役、未被占用。
    /// </summary>
    public bool AddEntry(AudioCatalogEntry entry) => AddEntry(entry, out _);

    public bool AddEntry(AudioCatalogEntry entry, out string error)
    {
        error = null;
        if (entry == null) { error = "条目为空"; return false; }
        if (entry.id <= 0) { error = $"编号必须 > 0（当前 {entry.id}）"; return false; }
        if (entry.id < GetIdRangeMin(entry.category) || entry.id > GetIdRangeMax(entry.category))
        {
            error = $"编号 {entry.id} 超出 {entry.category} 的区间 {GetIdRangeMin(entry.category)}–{GetIdRangeMax(entry.category)}";
            return false;
        }
        if (retiredIds != null && retiredIds.Contains(entry.id))
        {
            error = $"编号 {entry.id} 已退役，不能复用";
            return false;
        }
        if (ContainsId(entry.id))
        {
            error = $"编号 {entry.id} 已被占用";
            return false;
        }

        if (entries == null) entries = new List<AudioCatalogEntry>();
        entries.Add(entry);

        if (_byId == null) RebuildIndex();
        else if (!_byId.ContainsKey(entry.id)) _byId.Add(entry.id, entry);

        return true;
    }

    /// <summary>改号前置校验（不改状态）：新号必须 > 0、区间合法、未退役、未占用。</summary>
    public bool CanSetEntryId(AudioCatalogEntry entry, int newId, out string error)
    {
        error = null;
        if (entry == null) { error = "条目为空"; return false; }
        if (newId == entry.id) return true;
        if (newId <= 0) { error = $"编号必须 > 0（当前 {newId}）"; return false; }
        if (newId < GetIdRangeMin(entry.category) || newId > GetIdRangeMax(entry.category))
        {
            error = $"编号 {newId} 超出 {entry.category} 的区间 {GetIdRangeMin(entry.category)}–{GetIdRangeMax(entry.category)}";
            return false;
        }
        if (retiredIds != null && retiredIds.Contains(newId))
        {
            error = $"编号 {newId} 已退役，不能复用";
            return false;
        }
        if (ContainsId(newId))
        {
            error = $"编号 {newId} 已被占用";
            return false;
        }
        return true;
    }

    /// <summary>改分类前置校验：编号必须落在新分类的区间内（否则先改号再改分类）。</summary>
    public bool CanSetEntryCategory(AudioCatalogEntry entry, AudioCategory newCategory, out string error)
    {
        error = null;
        if (entry == null) { error = "条目为空"; return false; }
        if (newCategory == entry.category) return true;
        if (entry.id < GetIdRangeMin(newCategory) || entry.id > GetIdRangeMax(newCategory))
        {
            error = $"编号 {entry.id} 不在 {newCategory} 的区间 {GetIdRangeMin(newCategory)}–{GetIdRangeMax(newCategory)} 内；请先改号再改分类";
            return false;
        }
        return true;
    }

    /// <summary>
    /// 一次操作同时改分类与编号（解决「先改号被旧分类拦、先改分类被旧号拦」）。
    /// 校验：新号 &gt; 0、落在新分类区间、未退役、未被占用（自己不算）。旧号进入 retiredIds。
    /// </summary>
    public bool TryMoveEntry(AudioCatalogEntry entry, AudioCategory newCategory, int newId, out string error)
    {
        error = null;
        if (entry == null) { error = "条目为空"; return false; }
        if (newId <= 0) { error = $"编号必须 > 0（当前 {newId}）"; return false; }
        if (newId < GetIdRangeMin(newCategory) || newId > GetIdRangeMax(newCategory))
        {
            error = $"编号 {newId} 超出 {newCategory} 的区间 {GetIdRangeMin(newCategory)}–{GetIdRangeMax(newCategory)}";
            return false;
        }
        if (newId != entry.id && retiredIds != null && retiredIds.Contains(newId))
        {
            error = $"编号 {newId} 已退役，不能复用";
            return false;
        }
        if (newId != entry.id && ContainsId(newId))
        {
            error = $"编号 {newId} 已被占用";
            return false;
        }

        int oldId = entry.id;
        entry.category = newCategory;
        entry.id = newId;

        if (oldId > 0 && oldId != newId)
        {
            if (retiredIds == null) retiredIds = new List<int>();
            if (!retiredIds.Contains(oldId)) retiredIds.Add(oldId);
        }
        _byId = null;
        RebuildIndex();
        return true;
    }

    /// <summary>改号：校验通过才写入；旧编号进入 retiredIds，不再自动复用。</summary>
    public bool TrySetEntryId(AudioCatalogEntry entry, int newId, out string error)
    {
        if (!CanSetEntryId(entry, newId, out error)) return false;
        if (entry == null || newId == entry.id) return true;

        int oldId = entry.id;
        entry.id = newId;

        if (oldId > 0)
        {
            if (retiredIds == null) retiredIds = new List<int>();
            if (!retiredIds.Contains(oldId)) retiredIds.Add(oldId);
        }

        _byId = null;
        RebuildIndex();
        return true;
    }

    public bool ContainsId(int id)
    {
        if (_byId == null) RebuildIndex();
        return _byId.ContainsKey(id);
    }

    /// <summary>按分类区间分配一个未被占用、也从未退役的编号；区间耗尽返回 -1。</summary>
    public int AllocateId(AudioCategory category)
    {
        int min = GetIdRangeMin(category);
        int max = GetIdRangeMax(category);
        for (int id = min; id <= max; id++)
        {
            if (retiredIds != null && retiredIds.Contains(id)) continue;
            if (ContainsId(id)) continue;
            return id;
        }
        return -1;
    }

    /// <summary>
    /// 删除条目并把编号记入 retiredIds（不再复用）。调用方负责 SetDirty/Save。
    /// </summary>
    public bool RemoveEntry(AudioCatalogEntry entry)
    {
        if (entry == null || entries == null) return false;
        if (!entries.Remove(entry)) return false;

        if (entry.id > 0)
        {
            if (retiredIds == null) retiredIds = new List<int>();
            if (!retiredIds.Contains(entry.id)) retiredIds.Add(entry.id);
        }
        _byId = null;
        return true;
    }

    public void RebuildIndex()
    {
        _byId = new Dictionary<int, AudioCatalogEntry>();
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            AudioCatalogEntry entry = entries[i];
            if (entry == null || entry.id <= 0) continue;
            if (_byId.ContainsKey(entry.id))
            {
                Debug.LogWarning($"[AudioCatalog] 编号重复: {entry.id} ({entry.displayName})");
                continue;
            }
            _byId.Add(entry.id, entry);
        }
    }

    public bool TryGet(int id, out AudioCatalogEntry entry)
    {
        if (_byId == null) RebuildIndex();
        return _byId.TryGetValue(id, out entry);
    }

    public AudioCatalogEntry Find(int id)
    {
        TryGet(id, out AudioCatalogEntry entry);
        return entry;
    }

    /// <summary>编辑器保存前重建索引。</summary>
    private void OnValidate()
    {
        _byId = null;
    }
}
