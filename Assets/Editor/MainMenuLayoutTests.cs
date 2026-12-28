using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单（PSD 拳击菜单）结构校验：MainMenuPsdBuilder 生成的 prefab 必须接好拳头、模块、黑屏遮罩与音效编号。
/// 模块按 PSD 叠放、互相压边是设计本意，所以点击按像素 alpha 判定（图片必须可读）。
/// </summary>
public class MainMenuLayoutTests
{
    private const string PrefabPath = MainMenuPsdBuilder.PrefabPath;

    private static GameObject LoadPrefab()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Assert.IsNotNull(prefab, "缺少 prefab: " + PrefabPath);
        return prefab;
    }

    [Test]
    public void MainMenu_HasPunchMenuWiring()
    {
        var prefab = LoadPrefab();
        var panel = prefab.GetComponent<MainMenuPanel>();
        var controller = prefab.GetComponent<PunchMenuController>();
        Assert.IsNotNull(panel, "根节点缺少 MainMenuPanel");
        Assert.IsNotNull(controller, "根节点缺少 PunchMenuController");
        Assert.IsNotNull(controller.EditorStage, "PunchMenuController 未接 Stage");
        Assert.IsNotNull(controller.EditorFist, "PunchMenuController 未接拳头（PSD「拳击」组）");
        Assert.IsTrue(controller.EditorModules.All(m => m != null), "模块列表里有空引用");
    }

    [Test]
    public void MainMenu_HasCoreActions()
    {
        var controller = LoadPrefab().GetComponent<PunchMenuController>();
        var actions = new HashSet<MainMenuAction>(
            controller.EditorModules.Where(m => m != null && m.IsButton).Select(m => m.Action));
        foreach (var required in new[] { MainMenuAction.NewGame, MainMenuAction.Settings, MainMenuAction.Quit })
            Assert.IsTrue(actions.Contains(required), "主菜单缺少功能模块: " + required);

        var buttons = controller.EditorModules.Where(m => m != null && m.IsButton).ToList();
        Assert.AreEqual(buttons.Count, buttons.Select(m => m.Action).Distinct().Count(), "同一功能出现了多个模块");
    }

    [Test]
    public void MainMenu_ButtonsUsePixelHitTest()
    {
        var controller = LoadPrefab().GetComponent<PunchMenuController>();
        foreach (var m in controller.EditorModules.Where(m => m != null && m.IsButton))
        {
            var img = m.GetComponent<Image>();
            Assert.IsNotNull(img, m.name + " 缺少 Image");
            Assert.IsTrue(img.raycastTarget, m.name + " 需要接收点击");
            Assert.IsNotNull(img.sprite, m.name + " 缺少图片");
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(img.sprite)) as TextureImporter;
            Assert.IsNotNull(importer, m.name + " 的图片不是贴图资源");
            Assert.IsTrue(importer.isReadable, m.name + " 的图片需要勾选 Read/Write（按像素判定点击）");
            Assert.Greater(m.Body.width, 0f, m.name + " 实体范围为空");
        }
    }

    [Test]
    public void MainMenu_SfxIdsRegisteredInCatalog()
    {
        var controller = LoadPrefab().GetComponent<PunchMenuController>();
        var catalog = AssetDatabase.LoadAssetAtPath<AudioCatalog>(AudioCatalogSetup.CatalogPath);
        Assert.IsNotNull(catalog, "缺少 AudioCatalog");
        catalog.RebuildIndex();

        Assert.Greater(controller.EditorWhooshSfxId, 0, "出拳音效未配置");
        Assert.IsTrue(catalog.ContainsId(controller.EditorWhooshSfxId), "出拳音效编号不在 AudioCatalog");
        foreach (var m in controller.EditorModules.Where(m => m != null))
        {
            if (m.IsButton)
            {
                Assert.Greater(m.HitSfxId, 0, m.name + " 未配置击飞音效");
                Assert.IsTrue(catalog.ContainsId(m.HitSfxId), m.name + " 的击飞音效编号不在 AudioCatalog: " + m.HitSfxId);
            }
            if (m.LandSfxId > 0)
                Assert.IsTrue(catalog.ContainsId(m.LandSfxId), m.name + " 的落地音效编号不在 AudioCatalog: " + m.LandSfxId);
        }
    }

    [Test]
    public void MainMenu_FadeOverlayIsTopmostAndHidden()
    {
        var prefab = LoadPrefab();
        var fade = prefab.transform.Find("Fade");
        Assert.IsNotNull(fade, "缺少黑屏遮罩 Fade");
        Assert.AreEqual(prefab.transform.childCount - 1, fade.GetSiblingIndex(), "黑屏遮罩必须在最上层");
        var img = fade.GetComponent<Image>();
        Assert.IsNotNull(img);
        Assert.AreEqual(0f, img.color.a, 0.001f, "黑屏遮罩初始必须透明");
        Assert.IsFalse(img.raycastTarget, "黑屏遮罩初始不能挡点击");
    }
}
