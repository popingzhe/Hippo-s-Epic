using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

public class SceneController : MonoBehaviour
{
    public void LoadScene(string sceneName, Action<float> onProgress = null, Action<bool> onLoaded = null)
    {
        StartCoroutine(LoadSceneRoutine(sceneName, onProgress, onLoaded));
    }

    private EventSystem _preservedEventSystem;

    private IEnumerator LoadSceneRoutine(string sceneName, Action<float> onProgress, Action<bool> onLoaded)
    {
        _preservedEventSystem = FindObjectOfType<EventSystem>();
        if (_preservedEventSystem != null)
        {
            _preservedEventSystem.enabled = false;
            var esGo = _preservedEventSystem.transform.root.gameObject;
            if (esGo != _preservedEventSystem.gameObject)
            {
                _preservedEventSystem.transform.SetParent(null);
                esGo = _preservedEventSystem.gameObject;
            }
            DontDestroyOnLoad(esGo);
        }

        string addressableKey = $"Assets/Scenes/{sceneName}";
        var handle = Addressables.LoadSceneAsync(addressableKey, activateOnLoad: false);
        yield return handle;

        bool succeeded = false;
        if (handle.IsValid() && handle.Status == AsyncOperationStatus.Succeeded)
        {
            onProgress?.Invoke(1f);
            yield return handle.Result.ActivateAsync();
            succeeded = true;
        }
        else
        {
            if (handle.IsValid())
                Addressables.Release(handle);
            yield return LoadBuildSettingsScene(sceneName, onProgress, ok => succeeded = ok);
        }

        RemoveDuplicateEventSystems();

        if (_preservedEventSystem != null)
            _preservedEventSystem.enabled = true;

        onLoaded?.Invoke(succeeded);
    }

    private IEnumerator LoadBuildSettingsScene(string sceneName, Action<float> onProgress, Action<bool> onResult = null)
    {
        AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName);
        if (operation == null)
        {
            Debug.LogError($"[SceneController] 场景加载失败: {sceneName}");
            onResult?.Invoke(false);
            yield break;
        }

        operation.allowSceneActivation = false;

        while (operation.progress < 0.9f)
        {
            float progress = Mathf.Clamp01(operation.progress / 0.9f);
            onProgress?.Invoke(progress);
            yield return null;
        }

        onProgress?.Invoke(1f);

        operation.allowSceneActivation = true;
        while (!operation.isDone)
            yield return null;

        onResult?.Invoke(true);
    }

    private void RemoveDuplicateEventSystems()
    {
        var systems = FindObjectsOfType<EventSystem>();
        foreach (var sys in systems)
        {
            if (sys != _preservedEventSystem)
                Destroy(sys.gameObject);
        }
    }
}
