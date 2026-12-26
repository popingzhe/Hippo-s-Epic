using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 创建/重建 GameAudio.mixer：
/// Master → BGM / SFX 两组；暴露 BGMVolume / SFXVolume 两个音量参数。
/// （Unity 的 AudioMixerController 只有 internal API，这里用反射调用其编辑器接口。）
/// </summary>
public static class AudioMixerSetup
{
    public const string MixerPath = "Assets/Audio/Mixer/GameAudio.mixer";
    public const string BgmGroupName = "BGM";
    public const string SfxGroupName = "SFX";
    public const string BgmVolumeParam = "BGMVolume";
    public const string SfxVolumeParam = "SFXVolume";

    [MenuItem("Tools/Audio/重建 GameAudio Mixer")]
    public static void Setup()
    {
        Type controllerType = FindType("UnityEditor.Audio.AudioMixerController");
        Type groupType = FindType("UnityEditor.Audio.AudioMixerGroupController");
        Type pathType = FindType("UnityEditor.Audio.AudioParameterPath");
        Type groupPathType = FindType("UnityEditor.Audio.AudioGroupParameterPath");
        Type exposedType = FindType("UnityEditor.Audio.ExposedAudioParameter");

        if (controllerType == null || groupType == null || pathType == null || groupPathType == null || exposedType == null)
        {
            Debug.LogError("[AudioMixerSetup] 找不到 UnityEditor.Audio 类型，无法创建 Mixer");
            return;
        }

        if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(MixerPath) != null)
        {
            Debug.Log($"[AudioMixerSetup] {MixerPath} 已存在，复用不重建（避免 GUID 改变、场景引用丢失）");
            return;
        }
        Directory.CreateDirectory("Assets/Audio/Mixer");

        object controller = controllerType
            .GetMethod("CreateMixerControllerAtPath", BindingFlags.Public | BindingFlags.Static)
            .Invoke(null, new object[] { MixerPath });

        MethodInfo createGroup = controllerType.GetMethod("CreateNewGroup", BindingFlags.Public | BindingFlags.Instance);
        object bgm = createGroup.Invoke(controller, new object[] { BgmGroupName, false });
        object sfx = createGroup.Invoke(controller, new object[] { SfxGroupName, false });
        object master = controllerType.GetProperty("masterGroup").GetValue(controller);

        MethodInfo addChild = controllerType.GetMethod("AddChildToParent", BindingFlags.Public | BindingFlags.Instance);
        addChild.Invoke(controller, new object[] { bgm, master });
        addChild.Invoke(controller, new object[] { sfx, master });

        MethodInfo getVolGuid = groupType.GetMethod("GetGUIDForVolume", BindingFlags.Public | BindingFlags.Instance);
        MethodInfo addExposed = controllerType.GetMethod("AddExposedParameter", BindingFlags.Public | BindingFlags.Instance);
        ConstructorInfo groupPathCtor = groupPathType.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            new[] { groupType, getVolGuid.ReturnType }, null);

        if (groupPathCtor == null)
        {
            Debug.LogError("[AudioMixerSetup] AudioGroupParameterPath 构造器未找到");
            return;
        }

        foreach (object group in new[] { bgm, sfx })
        {
            object guid = getVolGuid.Invoke(group, null);
            object path = groupPathCtor.Invoke(new[] { group, guid });
            addExposed.Invoke(controller, new object[] { path });
        }

        PropertyInfo exposedProp = controllerType.GetProperty("exposedParameters");
        Array exposed = (Array)exposedProp.GetValue(controller);
        FieldInfo nameField = exposedType.GetField("name");
        string[] names = { BgmVolumeParam, SfxVolumeParam };
        for (int i = 0; i < exposed.Length && i < names.Length; i++)
        {
            object item = exposed.GetValue(i);
            nameField.SetValue(item, names[i]);
            exposed.SetValue(item, i);
        }
        exposedProp.SetValue(controller, exposed);

        EditorUtility.SetDirty((UnityEngine.Object)controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"[AudioMixerSetup] 已创建 {MixerPath}，暴露参数 {exposed.Length} 个: {BgmVolumeParam}/{SfxVolumeParam}");
    }

    private static Type FindType(string fullName)
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = asm.GetType(fullName);
            if (type != null) return type;
        }
        return null;
    }
}
