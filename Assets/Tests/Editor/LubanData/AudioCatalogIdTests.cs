using NUnit.Framework;
using UnityEngine;

/// <summary>编号分配与退役：按分类区间、跳过已用/已退役编号；删除后不自动复用。</summary>
class AudioCatalogIdTests
{
    private AudioCatalog catalog;

    [SetUp]
    public void Setup()
    {
        catalog = ScriptableObject.CreateInstance<AudioCatalog>();
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(catalog);
    }

    [Test]
    public void AllocateId_StartsAtCategoryRangeStart()
    {
        Assert.AreEqual(10001, catalog.AllocateId(AudioCategory.BGM));
        Assert.AreEqual(20001, catalog.AllocateId(AudioCategory.UI));
        Assert.AreEqual(30001, catalog.AllocateId(AudioCategory.Interaction));
        Assert.AreEqual(40001, catalog.AllocateId(AudioCategory.Battle));
        Assert.AreEqual(50001, catalog.AllocateId(AudioCategory.Dialog));
        Assert.AreEqual(60001, catalog.AllocateId(AudioCategory.Other));
    }

    [Test]
    public void AllocateId_SkipsExistingIds()
    {
        catalog.entries.Add(new AudioCatalogEntry { id = 10001 });
        catalog.entries.Add(new AudioCatalogEntry { id = 10002 });
        catalog.RebuildIndex();

        Assert.AreEqual(10003, catalog.AllocateId(AudioCategory.BGM));
    }

    [Test]
    public void RemoveEntry_RetiresId_SoNextAllocateDoesNotReuseIt()
    {
        var e1 = new AudioCatalogEntry { id = 10001, displayName = "A" };
        var e2 = new AudioCatalogEntry { id = 10002, displayName = "B" };
        catalog.entries.Add(e1);
        catalog.entries.Add(e2);
        catalog.RebuildIndex();

        Assert.IsTrue(catalog.RemoveEntry(e1));
        Assert.IsTrue(catalog.retiredIds.Contains(10001));
        Assert.IsFalse(catalog.ContainsId(10001));

        Assert.AreEqual(10003, catalog.AllocateId(AudioCategory.BGM), "被删除的 10001 不能自动复用");

        // 再删 10002，新的分配也不复用 10002
        Assert.IsTrue(catalog.RemoveEntry(e2));
        Assert.AreEqual(10003, catalog.AllocateId(AudioCategory.BGM));
    }

    [Test]
    public void RetiredIds_DoNotAffectOtherCategoryRanges()
    {
        catalog.retiredIds.Add(10001);
        Assert.AreEqual(10002, catalog.AllocateId(AudioCategory.BGM));
        Assert.AreEqual(20001, catalog.AllocateId(AudioCategory.UI));
    }

    [Test]
    public void IdRangeMax_MatchesDocumentedRanges()
    {
        Assert.AreEqual(19999, AudioCatalog.GetIdRangeMax(AudioCategory.BGM));
        Assert.AreEqual(29999, AudioCatalog.GetIdRangeMax(AudioCategory.UI));
        Assert.AreEqual(39999, AudioCatalog.GetIdRangeMax(AudioCategory.Interaction));
        Assert.AreEqual(49999, AudioCatalog.GetIdRangeMax(AudioCategory.Battle));
        Assert.AreEqual(59999, AudioCatalog.GetIdRangeMax(AudioCategory.Dialog));
        Assert.AreEqual(69999, AudioCatalog.GetIdRangeMax(AudioCategory.Other));
    }

    [Test]
    public void AddEntry_UpdatesIndex_SoBatchAllocateYieldsDistinctIds()
    {
        // 复现「批量导入连续分配同号」：每次 Add 后立刻 Allocate 必须拿到新号
        int a = catalog.AllocateId(AudioCategory.UI);
        catalog.AddEntry(new AudioCatalogEntry { id = a, category = AudioCategory.UI });
        int b = catalog.AllocateId(AudioCategory.UI);
        catalog.AddEntry(new AudioCatalogEntry { id = b, category = AudioCategory.UI });
        int c = catalog.AllocateId(AudioCategory.UI);
        catalog.AddEntry(new AudioCatalogEntry { id = c, category = AudioCategory.UI });

        CollectionAssert.AreEqual(new[] { 20001, 20002, 20003 }, new[] { a, b, c });
    }

    [Test]
    public void AllocateId_StopsAtRangeMax_ThenReturnsMinusOne()
    {
        int count = 0;
        while (true)
        {
            int id = catalog.AllocateId(AudioCategory.BGM);
            if (id < 0) break;
            Assert.LessOrEqual(id, 19999, "不能分配超出文档上限");
            catalog.AddEntry(new AudioCatalogEntry { id = id, category = AudioCategory.BGM });
            count++;
            if (count > 10000) Assert.Fail("分配未终止");
        }
        Assert.AreEqual(9999, count, "10001–19999 共 9999 个号");
    }

    [Test]
    public void DeleteRetire_PersistsToAsset_AndReloadStillRetired()
    {
        const string path = "Assets/Configs/Audio/__test_catalog_persist.asset";
        try
        {
            System.IO.Directory.CreateDirectory("Assets/Configs/Audio");
            AudioCatalog temp = ScriptableObject.CreateInstance<AudioCatalog>();
            temp.entries.Add(new AudioCatalogEntry { id = 10001, displayName = "A" });
            UnityEditor.AssetDatabase.CreateAsset(temp, path);
            UnityEditor.AssetDatabase.SaveAssets();

            temp.RemoveEntry(temp.entries[0]);
            UnityEditor.EditorUtility.SetDirty(temp);
            UnityEditor.AssetDatabase.SaveAssets();

            string yaml = System.IO.File.ReadAllText(path);
            StringAssert.Contains("retiredIds", yaml, "退役编号应写进资产");

            UnityEditor.AssetDatabase.ImportAsset(path, UnityEditor.ImportAssetOptions.ForceUpdate);
            AudioCatalog reloaded = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioCatalog>(path);
            Assert.IsNotNull(reloaded);
            Assert.IsTrue(reloaded.retiredIds.Contains(10001), "重载后退役编号仍在");
            Assert.AreEqual(10002, reloaded.AllocateId(AudioCategory.BGM), "重载后也不复用 10001");
        }
        finally
        {
            UnityEditor.AssetDatabase.DeleteAsset(path);
            UnityEditor.AssetDatabase.Refresh();
        }
    }

    [Test]
    public void AddEntry_RejectsZeroDuplicateAndOutOfRange()
    {
        Assert.IsFalse(catalog.AddEntry(new AudioCatalogEntry { id = 0, category = AudioCategory.UI }, out string e1), "0 不能加入");
        Assert.IsNotNull(e1);

        Assert.IsTrue(catalog.AddEntry(new AudioCatalogEntry { id = 20001, category = AudioCategory.UI }));

        Assert.IsFalse(catalog.AddEntry(new AudioCatalogEntry { id = 20001, category = AudioCategory.UI }, out string e2), "重复编号不能加入");
        Assert.IsNotNull(e2);

        Assert.IsFalse(catalog.AddEntry(new AudioCatalogEntry { id = 10001, category = AudioCategory.UI }, out string e3), "跨区间编号不能加入");
        Assert.IsNotNull(e3);
    }

    [Test]
    public void TrySetEntryId_ValidatesAndRetiresOldId()
    {
        var entry = new AudioCatalogEntry { id = 20001, category = AudioCategory.UI };
        catalog.AddEntry(entry);
        catalog.AddEntry(new AudioCatalogEntry { id = 20002, category = AudioCategory.UI });

        Assert.IsFalse(catalog.CanSetEntryId(entry, 0, out string err0), "0 非法");
        Assert.IsFalse(catalog.CanSetEntryId(entry, 20002, out string errDup), "重复号非法");
        Assert.IsFalse(catalog.CanSetEntryId(entry, 10001, out string errRange), "跨区间非法");
        Assert.AreEqual(20001, entry.id, "校验失败不改动");

        Assert.IsTrue(catalog.TrySetEntryId(entry, 20010, out _));
        Assert.AreEqual(20010, entry.id);
        Assert.IsTrue(catalog.retiredIds.Contains(20001), "旧号进入退役列表");
        Assert.IsFalse(catalog.CanSetEntryId(entry, 20001, out string errRetired), "退役号不能改回去");
        Assert.AreEqual(20003, catalog.AllocateId(AudioCategory.UI), "旧号 20001 不再自动复用");
    }

    [Test]
    public void TryMoveEntry_ChangesCategoryAndId_InOneStep_WithOldIdRetired()
    {
        var entry = new AudioCatalogEntry { id = 20001, category = AudioCategory.UI };
        catalog.AddEntry(entry);

        // 旧路径的死结：先改号被旧分类拦、先改分类被旧号拦
        Assert.IsFalse(catalog.CanSetEntryId(entry, 10001, out _), "UI 条目直接改 10001 被旧分类拦");
        Assert.IsFalse(catalog.CanSetEntryCategory(entry, AudioCategory.BGM, out _), "先改 BGM 被 20001 不在区间拦");

        // 一次操作：UI 20001 → BGM 10001
        Assert.IsTrue(catalog.TryMoveEntry(entry, AudioCategory.BGM, 10001, out string err), err);
        Assert.AreEqual(AudioCategory.BGM, entry.category);
        Assert.AreEqual(10001, entry.id);
        Assert.IsTrue(catalog.retiredIds.Contains(20001), "旧号 20001 退役");
        Assert.IsTrue(catalog.ContainsId(10001), "新号进索引");
        Assert.IsFalse(catalog.ContainsId(20001), "旧号不在索引");

        // 校验仍然在：越界 / 重复 / 退役号都拒绝
        Assert.IsFalse(catalog.TryMoveEntry(entry, AudioCategory.BGM, 20002, out string e1), "跨区间号");
        Assert.IsNotNull(e1);
        catalog.AddEntry(new AudioCatalogEntry { id = 10002, category = AudioCategory.BGM });
        Assert.IsFalse(catalog.TryMoveEntry(entry, AudioCategory.BGM, 10002, out string e2), "占用号");
        Assert.IsNotNull(e2);
        Assert.IsFalse(catalog.TryMoveEntry(entry, AudioCategory.UI, 20001, out string e3), "已退役号不能复用");
        Assert.IsNotNull(e3);
        Assert.AreEqual(10001, entry.id, "失败不改动");
    }
}
