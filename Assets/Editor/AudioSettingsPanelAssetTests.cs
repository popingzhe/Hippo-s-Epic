using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>P7 音量设置面板 prefab 的资产级检查：组件与 Inspector 引用已序列化。</summary>
public class AudioSettingsPanelAssetTests
{
    private const string PrefabPath = "Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab";

    [Test]
    public void Prefab_HasComponentAndBoundReferences()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Assert.IsNotNull(prefab, "缺少 prefab: " + PrefabPath);

        var panel = prefab.GetComponent<AudioSettingsPanel>();
        Assert.IsNotNull(panel, "prefab 根节点缺少 AudioSettingsPanel 组件");

        var so = new SerializedObject(panel);
        Assert.IsInstanceOf<Slider>(so.FindProperty("bgmSlider").objectReferenceValue, "bgmSlider 未绑定");
        Assert.IsInstanceOf<Slider>(so.FindProperty("sfxSlider").objectReferenceValue, "sfxSlider 未绑定");
        Assert.IsInstanceOf<Button>(so.FindProperty("closeButton").objectReferenceValue, "closeButton 未绑定");
    }

    [Test]
    public void Prefab_RegisteredAsAddressable()
    {
        var settings = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings;
        Assert.IsNotNull(settings, "AddressableAssetSettings 为空");
        string guid = AssetDatabase.AssetPathToGUID(PrefabPath);
        var entry = settings.FindAssetEntry(guid);
        Assert.IsNotNull(entry, "AudioSettingsPanel 未注册为 Addressable");
        Assert.AreEqual("Assets/Prefabs/UI/Global/AudioSettingsPanel", entry.address,
            "Addressable 地址与 UIWindowRegistry 注册地址不一致");
    }
}
