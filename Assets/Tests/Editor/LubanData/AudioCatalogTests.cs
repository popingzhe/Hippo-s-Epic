using NUnit.Framework;
using UnityEngine;

class AudioCatalogTests
{
    private AudioCatalog catalog;

    [SetUp]
    public void Setup()
    {
        catalog = ScriptableObject.CreateInstance<AudioCatalog>();
        catalog.entries.Add(new AudioCatalogEntry { id = 10001, displayName = "主菜单音乐", category = AudioCategory.BGM });
        catalog.entries.Add(new AudioCatalogEntry { id = 20001, displayName = "按钮点击", category = AudioCategory.UI });
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(catalog);
    }

    [Test]
    public void TryGet_ById_ReturnsEntryAndCategory()
    {
        Assert.IsTrue(catalog.TryGet(10001, out AudioCatalogEntry entry));
        Assert.AreEqual("主菜单音乐", entry.displayName);
        Assert.AreEqual(AudioCategory.BGM, entry.category);
    }

    [Test]
    public void TryGet_MissingId_ReturnsFalse()
    {
        Assert.IsFalse(catalog.TryGet(99999, out AudioCatalogEntry entry));
        Assert.IsNull(entry);
    }

    [Test]
    public void DuplicateIds_KeepFirstEntry()
    {
        catalog.entries.Add(new AudioCatalogEntry { id = 20001, displayName = "重复条目" });
        Assert.IsTrue(catalog.TryGet(20001, out AudioCatalogEntry entry));
        Assert.AreEqual("按钮点击", entry.displayName);
    }

    [Test]
    public void NonPositiveIds_AreIgnored()
    {
        catalog.entries.Add(new AudioCatalogEntry { id = 0, displayName = "零编号" });
        catalog.entries.Add(new AudioCatalogEntry { id = -1, displayName = "负编号" });
        Assert.IsFalse(catalog.TryGet(0, out _));
        Assert.IsFalse(catalog.TryGet(-1, out _));
    }

    [Test]
    public void Entry_Defaults_MatchSpec()
    {
        var entry = new AudioCatalogEntry();
        Assert.AreEqual(1f, entry.volume);
        Assert.AreEqual(1f, entry.pitch);
        Assert.AreEqual(0f, entry.startTime);
        Assert.AreEqual(0f, entry.endTime);
        Assert.AreEqual(1, entry.maxInstances);
        Assert.IsFalse(entry.loop);
        Assert.IsFalse(entry.preload);
    }
}
