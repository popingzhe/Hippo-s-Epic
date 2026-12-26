using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Audio;

/// <summary>
/// GameAudio.mixer 资产本身：Master 下 BGM/SFX 两组，且暴露了 BGMVolume / SFXVolume。
/// （EditMode 下 AudioMixer.SetFloat 会因「snapshots are currently being edited」返回 false，
///  所以这里用资产内容校验暴露参数，实际 SetFloat 效果留待 PlayMode/实机验证。）
/// </summary>
class AudioMixerAssetTests
{
    private const string MixerPath = "Assets/Audio/Mixer/GameAudio.mixer";

    [Test]
    public void Mixer_HasBgmAndSfxGroups_AndExposedVolumeParams()
    {
        AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        Assert.IsNotNull(mixer, "GameAudio.mixer 资产必须存在");

        Assert.AreEqual(1, mixer.FindMatchingGroups("BGM").Length, "应有 BGM 组");
        Assert.AreEqual(1, mixer.FindMatchingGroups("SFX").Length, "应有 SFX 组");

        string yaml = File.ReadAllText(MixerPath);
        StringAssert.Contains("name: BGMVolume", yaml, "应暴露 BGMVolume 参数");
        StringAssert.Contains("name: SFXVolume", yaml, "应暴露 SFXVolume 参数");

        // 暴露参数的 guid 必须等于对应分组音量参数的 guid
        string bgmVolumeGuid = System.Text.RegularExpressions.Regex.Match(
            yaml, @"m_Name: BGM\r?\n\s+m_AudioMixer:.*?\r?\n\s+m_GroupID: .*?\r?\n\s+m_Children:.*?\r?\n\s+m_Volume: ([0-9a-f]+)",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        Assert.IsFalse(string.IsNullOrEmpty(bgmVolumeGuid), "解析 BGM 组音量 guid 失败");

        string exposedBlock = yaml.Substring(yaml.IndexOf("m_ExposedParameters", System.StringComparison.Ordinal));
        StringAssert.Contains(bgmVolumeGuid, exposedBlock, "BGMVolume 暴露参数应指向 BGM 组音量");
    }
}
