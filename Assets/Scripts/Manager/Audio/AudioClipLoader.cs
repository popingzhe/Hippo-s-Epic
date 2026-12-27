using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>一次音频资源加载的抽象（默认实现走 Addressables，测试可注入假实现）。</summary>
public interface IAudioClipLoad
{
    bool IsDone { get; }
    AudioClip Result { get; }
    void OnCompleted(Action<AudioClip> callback);
    void Release();
}

public sealed class AddressablesAudioClipLoad : IAudioClipLoad
{
    private readonly AsyncOperationHandle<AudioClip> _handle;

    public AddressablesAudioClipLoad(AssetReference reference)
    {
        // 用 key 形式（Addressables.LoadAssetAsync(object key)）而不是 reference.LoadAssetAsync：
        // AssetReference.LoadAssetAsync 在释放前只能调一次，场景重载/换 loader 后再加载会报
        // "Attempting to load AssetReference that has already been loaded"。
        _handle = Addressables.LoadAssetAsync<AudioClip>(reference);
    }

    public bool IsDone => _handle.IsDone;

    public AudioClip Result =>
        _handle.Status == AsyncOperationStatus.Succeeded ? _handle.Result : null;

    public void OnCompleted(Action<AudioClip> callback)
    {
        if (callback == null) return;
        if (_handle.IsDone)
        {
            callback(Result);
            return;
        }
        _handle.Completed += op => callback(op.Status == AsyncOperationStatus.Succeeded ? op.Result : null);
    }

    public void Release()
    {
        if (_handle.IsValid()) Addressables.Release(_handle);
    }
}

/// <summary>
/// AudioCatalog 条目的音频加载器。
/// 按「资源键」复用加载：不同编号引用同一文件时共享一个请求和句柄；
/// 逐编号记录引用计数，引用归零且非常驻时释放；preload 条目常驻。
/// </summary>
public sealed class AudioClipLoader
{
    private sealed class ResourceState
    {
        public string key;
        public IAudioClipLoad load;
        public AudioClip clip;
        public bool loading;
        public bool resident;
        public List<Action<AudioClip>> waiters = new List<Action<AudioClip>>();
    }

    private readonly AudioCatalog _catalog;
    private readonly Func<AssetReference, IAudioClipLoad> _createLoad;
    private readonly Dictionary<string, ResourceState> _resources = new Dictionary<string, ResourceState>();
    private readonly Dictionary<int, string> _keyById = new Dictionary<int, string>();
    private readonly Dictionary<int, int> _refsById = new Dictionary<int, int>();
    private readonly Dictionary<string, int> _refCountByKey = new Dictionary<string, int>();

    /// <summary>测试/诊断用：真正发起过的加载次数。</summary>
    public int LoadStartCount { get; private set; }

    public AudioClipLoader(AudioCatalog catalog) : this(catalog, null) { }

    public AudioClipLoader(AudioCatalog catalog, Func<AssetReference, IAudioClipLoad> createLoad)
    {
        _catalog = catalog;
        _createLoad = createLoad ?? (reference => new AddressablesAudioClipLoad(reference));
    }

    /// <summary>资源键：优先 AssetGUID；同一文件的多条配置共享同一个键。</summary>
    public static string GetResourceKey(AudioCatalogEntry entry)
    {
        if (entry == null || entry.clip == null || !entry.clip.RuntimeKeyIsValid()) return null;
        string guid = entry.clip.AssetGUID;
        if (!string.IsNullOrEmpty(guid)) return guid;
        object key = entry.clip.RuntimeKey;
        return key != null ? key.ToString() : null;
    }

    /// <summary>占用一次引用并（必要时）异步加载；回调一定以 AudioClip 或 null 调用一次。</summary>
    public void Acquire(int id, Action<AudioClip> onLoaded)
    {
        if (_catalog == null || !_catalog.TryGet(id, out AudioCatalogEntry entry) || entry.clip == null)
        {
            onLoaded?.Invoke(null);
            return;
        }

        string key = GetResourceKey(entry);
        if (string.IsNullOrEmpty(key))
        {
            onLoaded?.Invoke(null);
            return;
        }

        _keyById[id] = key;
        _refsById[id] = (_refsById.TryGetValue(id, out int idRefs) ? idRefs : 0) + 1;
        _refCountByKey[key] = (_refCountByKey.TryGetValue(key, out int keyRefs) ? keyRefs : 0) + 1;

        if (_resources.TryGetValue(key, out ResourceState state))
        {
            if (state.clip != null)
            {
                onLoaded?.Invoke(state.clip);
                return;
            }
            state.waiters.Add(onLoaded);
            if (!state.loading) StartLoad(state, entry);
            return;
        }

        state = new ResourceState { key = key };
        _resources[key] = state;
        state.waiters.Add(onLoaded);
        StartLoad(state, entry);
    }

    /// <summary>归还一次引用；引用归零且非常驻时释放资源句柄。</summary>
    public void Release(int id)
    {
        if (!_refsById.TryGetValue(id, out int refs)) return;
        if (refs > 1) _refsById[id] = refs - 1;
        else _refsById.Remove(id);

        if (!_keyById.TryGetValue(id, out string key)) return;

        if (_refCountByKey.TryGetValue(key, out int keyRefs))
        {
            if (keyRefs > 1) _refCountByKey[key] = keyRefs - 1;
            else _refCountByKey.Remove(key);
        }

        CheckRelease(key);
    }

    /// <summary>把条目对应资源标为常驻（preload），不随引用归零释放。</summary>
    public void Preload(AudioCatalogEntry entry)
    {
        if (entry == null) return;
        string key = GetResourceKey(entry);
        if (string.IsNullOrEmpty(key)) return;

        if (_resources.TryGetValue(key, out ResourceState state))
        {
            state.resident = true;
            if (state.clip == null && !state.loading) StartLoad(state, entry);
            return;
        }

        state = new ResourceState { key = key, resident = true };
        _resources[key] = state;
        StartLoad(state, entry);
    }

    public void PreloadAll()
    {
        if (_catalog == null || _catalog.entries == null) return;
        for (int i = 0; i < _catalog.entries.Count; i++)
        {
            AudioCatalogEntry entry = _catalog.entries[i];
            if (entry != null && entry.preload) Preload(entry);
        }
    }

    public bool TryGetLoaded(int id, out AudioClip clip)
    {
        clip = null;
        if (_catalog == null || !_catalog.TryGet(id, out AudioCatalogEntry entry)) return false;
        string key = GetResourceKey(entry);
        if (string.IsNullOrEmpty(key)) return false;
        if (_resources.TryGetValue(key, out ResourceState state) && state.clip != null)
        {
            clip = state.clip;
            return true;
        }
        return false;
    }

    public int GetRefCount(int id)
    {
        return _refsById.TryGetValue(id, out int c) ? c : 0;
    }

    public int GetResourceRefCount(string key)
    {
        return _refCountByKey.TryGetValue(key, out int c) ? c : 0;
    }

    public int ResourceCount => _resources.Count;

    public void ReleaseAll()
    {
        foreach (KeyValuePair<string, ResourceState> kv in _resources)
            kv.Value.load?.Release();
        _resources.Clear();
        _keyById.Clear();
        _refsById.Clear();
        _refCountByKey.Clear();
    }

    private void StartLoad(ResourceState state, AudioCatalogEntry entry)
    {
        state.loading = true;
        LoadStartCount++;

        IAudioClipLoad load;
        try
        {
            load = _createLoad(entry.clip);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[AudioClipLoader] 音频 {entry.id} 加载异常: {e.Message}");
            state.loading = false;
            CompleteLoad(state, null);
            return;
        }

        state.load = load;
        load.OnCompleted(clip => CompleteLoad(state, clip));
    }

    private void CompleteLoad(ResourceState state, AudioClip clip)
    {
        state.loading = false;

        if (clip == null)
        {
            state.load?.Release();
            state.load = null;
            if (_resources.TryGetValue(state.key, out ResourceState current) && current == state)
                _resources.Remove(state.key);

            List<Action<AudioClip>> failed = state.waiters;
            state.waiters = new List<Action<AudioClip>>();
            for (int i = 0; i < failed.Count; i++) failed[i]?.Invoke(null);
            return;
        }

        state.clip = clip;

        List<Action<AudioClip>> waiters = state.waiters;
        state.waiters = new List<Action<AudioClip>>();
        for (int i = 0; i < waiters.Count; i++) waiters[i]?.Invoke(clip);

        CheckRelease(state.key);
    }

    private void CheckRelease(string key)
    {
        if (!_resources.TryGetValue(key, out ResourceState state)) return;
        if (state.clip == null || state.resident) return;
        int refs = _refCountByKey.TryGetValue(key, out int c) ? c : 0;
        if (refs > 0) return;

        state.load?.Release();
        state.load = null;
        state.clip = null;
        _resources.Remove(key);
    }
}
