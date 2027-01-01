# 《河马史诗》音效与 BGM 系统 · 策划使用说明

版本：V1.0（2026-12-27）
适用工程：Unity 2022.3.62f3，`dev` 分支
配套文档：`Docs/音效与BGM系统实施方案.md`（设计与规则）、`Docs/音效与BGM系统验收报告.md`（验收结果）

---

## 0. 一句话总览

- 音频按**编号**调用：一个编号 = 一条 `AudioCatalog` 配置（音频资源 + 音量/音调 + 起止片段 + 是否循环等）。
- **BGM** 只能同时播一首；**音效**可以叠加；两条音轨分别受「音乐音量」「音效音量」控制。
- 配置入口集中在三处：
  1. `Tools → 音频管理器`（导入素材、编号、试听、裁剪、查错）
  2. `Assets/Configs/Audio/*.asset`（资源库、通用音效、情绪预设、角色音色）
  3. Luban 表：`scene.xlsx`（场景 BGM）、`person.xlsx`（角色音色编号）、`dialogcontent.xlsx`（情绪/特殊音效覆盖）
- 没配的统统静音，但**不会报错、不影响业务**。

---

## 1. 目录与核心资产

```text
Assets/Audio/BGM/            背景音乐
Assets/Audio/SFX/UI/         界面音效
Assets/Audio/SFX/Interaction/ 交互音效
Assets/Audio/SFX/Battle/     战斗音效
Assets/Audio/SFX/Other/      其它音效
Assets/Audio/Dialog/         角色对话音效
Assets/Audio/Mixer/GameAudio.mixer   音量混音器（BGM / SFX 两条）
Assets/Configs/Audio/
  AudioCatalog.asset           音频资源库（编号 → 资源 + 参数）
  CommonAudioConfig.asset      通用操作音效映射（18 个事件 → 编号）
  EmotionPresets.asset         8 种情绪预设
  CharacterSoundProfile.asset  角色音色（默认角色音色，profileId=1）
Assets/Editor/Audio/AudioCatalogWindow.cs   Tools → 音频管理器
```

---

## 2. 导入音频素材

### 2.1 格式要求

| 项目 | 要求 |
|---|---|
| 推荐格式 | WAV PCM |
| 兼容格式 | OGG、MP3、FLAC、AIFF |
| 推荐采样率 | 44100 / 48000 Hz |
| 推荐位深 | 16 / 24 bit |
| BGM | 优先立体声 |
| 角色音效 / 短音效 | 优先单声道 |

### 2.2 在「音频管理器」里导入

1. 打开 `Tools → 音频管理器`。
2. `导入素材`：选一个音频文件 → 自动建一条配置并分配编号。
   `批量导入`：选文件夹 → 整批导入。
3. 选中左侧条目，右侧填写/调整：
   - **编号**（自动分配，可手改，必须是未被占用的编号）
   - **名称**（中文显示名）、**类型**（分类）
   - **资源**（AudioClip 引用）
   - **音量 / 音调**（基础值，0–1 / 1 为原调）
   - **开始时间 / 结束时间**（秒；结束 0 = 到文件结尾。**只改配置里的裁剪点，不修改原音频文件**）
   - **循环**、**预加载**（对话音色/短音效建议勾上：不预加载时首次发声要等资源加载，实测约 +85ms）、**最大并发数**
   - **备注**
4. 用 `试听 / 循环试听 / 停止试听` 现场听；`重置片段` 恢复整段。
5. `检查错误` 会统一校验（重复编号、空资源、越界片段、编号区间与分类不符等）。改完按 `保存`。

### 2.3 编号规则（全局唯一，10001–69999）

| 区间 | 用途 |
|---|---|
| 10001–19999 | BGM |
| 20001–29999 | UI 音效 |
| 30001–39999 | 场景交互音效 |
| 40001–49999 | 战斗音效 |
| 50001–59999 | 角色对话音效 |
| 60001–69999 | 其它 |

特殊值：`0` = 未配置（走默认/不播），`-1` = 明确禁止（仅支持覆盖的字段用）。

> 编号删除后不会自动复用；不要用「区间」在代码里判断类型（分类以 `AudioCatalog` 的 `category` 为准，运行时还有分类拦截）。

---

## 3. 通用操作音效（CommonAudioConfig）

`Assets/Configs/Audio/CommonAudioConfig.asset` 是「事件 → 编号」的映射表，挂在 `Scene_Init` 的 AudioManager 实例上。

| 事件 | 触发时机 |
|---|---|
| ButtonClick | 有效按钮点击（`UIAudioButton` 自动接，新按钮由 `UIAudioTrigger.Attach` 覆盖） |
| UISelect | 用户选中/打开开关或列表项（左键或键盘确认；运行时使用 20014） |
| UIBack | 用户取消/再次关闭开关、Esc/右键退回上一级（运行时使用 20015） |
| UIItemEmpty | 战斗翻找工具无可用物品（只提示并复位按钮，不打开物品面板；运行时使用 20016） |
| PanelOpen / PanelClose | 面板实际打开 / 实际关闭 |
| Interact | 有效交互（交互成功默认使用 30005） |
| Pickup | 获得物品 |
| GainBuff | 获得 Buff |
| Consume | 使用物品 |
| Teleport | 执行传送 |
| BattleAttack | 非言语伤害技能起手（动画启动时；已知纯 Buff/Heal 不触发；运行时使用 30001） |
| BattleHit | 非言语正伤害命中活目标（含被护盾吸收；`ResolvePendingHits`；含直接伤害物品；范围同批只算一次；运行时使用 30002） |
| BattleHeavyHit | 非言语正伤害造成击倒/击杀（范围同批只算一次；未配置回退 30002；运行时使用 40001） |
| BattleQuip | 言语类（嘴炮/阴阳怪气/骂街）攻击起手（未配置回退 30001；运行时使用 40002） |
| BattleSting | 言语类攻击命中/击倒（未配置回退 30002；运行时使用 40003） |
| BattleWin / BattleLose | 战斗胜利 / 失败（Flee 不播；运行时使用 30003 / 30004） |

- 全部可以不配（编号 0 → 不播）。
- 单个按钮想换音/静音：给按钮加 `UIAudioButton`，勾「覆盖编号」或「禁用」。
- 不要在业务里手写 `PlaySFX` 硬编码路径，统一走 `CommonAudio.Play(CommonAudioEvent.XXX)`。
- 旧号例外：`30001`–`30004` 是历史战斗保留号，分类仍为 `Battle`；不要因它们落在 30001–39999 区间就改号、改分类或当作场景交互音。新增战斗音统一从 `40001` 起。
- 战斗静音：已知纯 `Buff` / `Heal` 技能与纯治疗物品不出攻击起手或命中音；零伤害或已失效目标不触发命中音；范围伤害一批只响一次命中/击倒音。

---

## 4. 场景 / 地图 BGM

| 配置位置 | 字段 | 作用 |
|---|---|---|
| `DataTables/Datas/scene.xlsx` | `bgmId` | 场景默认音乐（0 = 无） |
| 地图对象上的 `Map` 组件（Inspector） | `Bgm Override Id` (`bgmOverrideId`) | 当前地图覆盖：`>0` 用指定编号，`0` 继承场景默认，`-1` 该地图静音 |

- 战斗场景音乐：给 `Scene_Battle` 的场景表记录配 `bgmId`。
- 主菜单音乐：给 `Scene_Init` 的场景表记录配 `bgmId`。
- 同场景切换地图、跨场景切地图都会重新解析「场景默认 + 地图覆盖」的最终编号；**同一编号保持播放进度不重头播**。
- 进入战斗会记录原音乐与进度，战斗结束返回原地图后恢复。
- 切场淡出/淡入默认 0.3 秒（可在 AudioManager 上改）。
- 场景表改完记得用 Luban 重新生成（并遵守备份 4 个手写文件的约定，见 §9）。

---

## 5. 角色对话音色与情绪

本作不做完整台词配音：**角色基础音色 + 情绪参数变种 + 特殊台词覆盖**。

### 5.1 给角色指定音色

1. `Assets → Create → Hippo/Audio/Character Sound Profile` 新建一份音色（或复用现成的 `CharacterSoundProfile.asset`）。
2. 填：`profileId`（唯一编号）、`displayName`、`baseSoundIds`（基础音效编号列表，如 50055–50066 河马·打字机）、`defaultVolume`、`defaultPitch`、`baseInterval`（基础播放间隔秒）、`emotionMap`（表情动画状态 → 情绪名）、`specialReplacements`（某情绪换特殊音效）、`avoidConsecutiveRepeat`。
3. 把资产加到 `Scene_Init` → AudioManager 的 `dialogVoiceProfiles` 数组里（启动时自动注册）。
4. 在 `person.xlsx` 的 `DialogSoundProfileId` 列填这份音色的 `profileId`（0 = 用默认音色 `CharacterSoundProfile_Default` 路人 50003–50024；旁白/无 speaker 才不发声）。

### 5.2 情绪预设

`Assets/Configs/Audio/EmotionPresets.asset`：8 种情绪（普通/愤怒/思考/紧张/疑惑/虚弱/兴奋/悲伤），每条有：

`intervalScale`（旧版间隔倍率，当前不生效）、`pitchScale`、`volumeScale`、`rhythmRandom`（旧版，当前不生效）、`pitchRandom`、`volumeRandom`、`sentenceEndPitchScale`（句末音调）、`sentenceEndVolumeScale`（句末音量）、`punctuationPauseScale`（标点停顿倍率）。当前按打字机「文字出现」驱动：`baseInterval` 是最短发声间隔，`pitchScale`/`volumeScale`/句末与随机仍生效。

- 已生效的倍率（`pitchScale`/`volumeScale`/句末/随机）都乘在**角色自身基础参数**上；`intervalScale`/`rhythmRandom` 为旧版残留，当前不参与计算。
- 默认表情映射：`idle/talk/talk2 → 普通`、`angry → 愤怒`、`think1 → 思考`，其它 → 普通。
- 改 `EmotionPresets.asset` 即可调听感，不用改代码；它挂在 AudioManager 的 `dialogEmotionPresets` 上。

### 5.3 逐句覆盖（`dialogcontent.xlsx`）

| 字段 | 说明 |
|---|---|
| `emotionOverride` | 强制情绪名（空 = 按表情自动匹配） |
| `dialogSfxOverride` | `0` 自动；`-1` 本句静音；`>0` 本句只播这个特殊音效（替代常规节奏音） |

### 5.4 播放规则（策划只需知道结论）

- 只让**当前说话人**发声；旁白（无音色）不响。
- 打字机每显示一个**有效文字**给一次发声机会：距上次发声 ≥ 角色 `baseInterval`（默认 0.08s）才响，不足则这次机会作废（不排队、不补播，不再乘情绪间隔倍率/抖动）；空格/换行/富文本标签不触发。
- 逗号 0.12s、句号/叹号/问号 0.25s、省略号/点 0.30s 停顿，再乘当前情绪的 `punctuationPauseScale`；停顿期间不显示新字、不产生新声（当前实现**不会硬停**已起播的声音，让它自然说完；换句/跳过/关闭窗口才停本句所有发声）。
- 省略号等停顿标点当帧会被截断：比如 `…<color=red>拳王骨裂</color>` 开头，先只显示「…」并静音，停顿结束才显示「拳」并发声。
- 句末 80% 进度起，音调/音量按进度渐变到句末值。
- 跳过、换句、关闭窗口：立刻停掉上一句所有发声与未完成加载，不补播。

---

## 6. 音量设置（游戏内 + 主菜单）

- 面板：`Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab`（两条滑块：音乐音量 / 音效音量，0–1，关闭按钮）。
- 入口：
  - 主菜单 `MainMenuPanel` 的「设置」按钮（`OnClickSettings`）
  - 游戏内 `MainPanelController` 的设置按钮（`OnClickSetting`）
- 写入 PlayerPrefs：`Audio.BGMVolume` / `Audio.SFXVolume`（默认 1，重开游戏保留；不写存档）。
- 想在别的 UI 里加入口：`uiManager.Open<AudioSettingsPanel>()` 即可。

---

## 7. Addressables 注册

- 音频资源需要是 Addressable，地址 = `Assets/...` 路径（不带扩展名）。
- 改完资源后执行菜单 `Tools → 自动设置 Addressable`（`AddressableAutoSetup.Setup()`）统一扫一遍：
  - `Assets/Audio/BGM` → 组 `AudioBGM`
  - `Assets/Audio/SFX` → 组 `AudioSFX`
  - `Assets/Audio/Dialog` → 组 `AudioDialog`
  - `Assets/Prefabs/UI` → 地址前缀 `Assets/Prefabs/UI`
- 窗口地址登记在 `Assets/Scripts/Launcher/UIWindowRegistry.cs`（新增窗口要同时在 `UIWindowRegistry.RegisterAll` 里登记地址，并同步 `InteractableOpenUITests` 的注册表断言）。

---

## 8. 自测怎么做

- EditMode 测试（Unity Test Runner → EditMode）：
  - 音频系统核心：`AudioManagerTests`、`AudioCatalogTests`、`AudioClipLoaderTests`、`AudioLoopPlanTests`、`AudioMixerAssetTests`、`CommonAudioTests`
  - 对话音色：`CharacterSoundProfileTests`、`DialogVoicePlayerTests`、`DialogVoiceAcceptanceTests`
  - 场景/UI：`SceneEntityTablesTests`、`SceneInteractionAudioTests`、`InteractableOpenUITests`、`AudioSettingsPanelAssetTests`
- 隔离副本（`play_iso`，companyName=`HippoIsoTest`）的 PlayMode 验收：`PlayModeDialogVoiceTests`、`PlayModeCommonAudioTests`、`PlayModeBattleSfxTests`、`PlayModeBuffTipAudioTests`、`PlayModeSceneBgmFlowTests`。
- 历史遗留的 71 条 EditMode 失败与本系统无关（见验收报告），不要当成回归。
- **当前验收状态**：验收报告 §四 22 项 = **21 ✅ / 1 ⚠️**；#16「同一角色不同情绪可听辨」需**用户实际听验**（v2 录音 `current_8a3d792_v2/cur_1003004_52_angry.wav` vs `cur_1003004_52_normal.wav`），自动化指标（freqRatio 1.224、8 tick）仅供参考。

---

## 9. 改表 / 重新生成 Luban 的注意事项

1. 本次涉及的表：`DataTables/Datas/scene.xlsx`、`person.xlsx`、`dialogcontent.xlsx`。
2. 生成前先备份 4 个手写文件：`LubanData.Gen.asmdef`、`DialogManager.cs`、`SpeakerSide.cs`、`OptionInfo.cs`；生成后原样恢复。
3. 生成产物：`Assets/Scripts/Gen/**`、`Assets/StreamingAssets/Gen/{bin,json}/**`。
4. 不要提交测试用的编号/测试音（仅隔离副本用）。

---

## 10. 常见问题

**Q：加了音频但不响？**
A：按顺序查——① 编号在 `AudioCatalog` 里存在且资源不为空；② 素材已 Addressable（跑一次 `Tools → 自动设置 Addressable`）；③ 对应配置引用了这个编号（场景 `bgmId` / 地图 `bgmOverrideId` / `CommonAudioConfig` / 角色 `profileId` + `person.DialogSoundProfileId`）；④ 音量是不是被调到 0。

**Q：改了 `AudioCatalog` 的片段但实际还是整段？**
A：`AudioCatalog` 改完要保存；运行时用的是 Addressable 加载的 AudioClip + 配置的 `startTime/endTime`（不改原文件）。

**Q：对话不发声但别的音效正常？**
A：先看 `person.xlsx` 的 `DialogSoundProfileId`：**0 现在会用默认音色（路人 50003–50024）不会静音**（当前正式数据：河马 1、教练 2、alien_01/02 3）；只有旁白（无 speaker）才不响；`dialogSfxOverride=-1` 会静音该句；再查该 profile 的 `baseSoundIds` 是否在 `AudioCatalog` 且已 Addressables。

**Q：能不能在代码里直接 `PlaySFX(文件名)`？**
A：不行。只按编号调用；字符串接口只做兼容保留。

---

## 11. 原创拳击/漫画音效（2027-01-01 增补）

新增与替换的 11 条音效均为本作原创素材：用 Stable Audio 3 `small-sfx` 离线生成候选，再选取单次干净瞬态进行剪辑、分层和响度校准；不含真人声、不含音乐。完整制作来源（prompt、seed、原始片段、剪辑参数、哈希）见随音效交付归档的 `manifest.json`。

| 编号 | 资源 / 显示名 | 分类 | 音量 | 最大并发 | 用途 / 触发规则 |
|---|---|---|---|---|---|
| 20001 | `ui_click_20001` 界面·按钮轻扣 | UI | 0.50 | 3 | 有效按钮点击（替换临时声） |
| 20014 | `ui_select_20014` 界面·选中轻敲 | UI | 0.70 | 3 | 开关/选项选中、有效选择输入 |
| 20015 | `ui_back_20015` 界面·返回回弹 | UI | 0.45 | 2 | 返回、Esc/右键取消、再次关闭开关 |
| 30005 | `interact_30005` 交互·轻叩纸卡 | Interaction | 0.52 | 2 | 交互成功默认通用音（场景未单独配置时） |
| 30001 | `combat_attack_30001` 战斗·拳套破风 | Battle | 0.58 | 2 | 非言语伤害技能起手（历史战斗保留号；替换临时声） |
| 30002 | `combat_hit_30002` 战斗·拳套命中 | Battle | 0.65 | 3 | 非言语正伤害普通命中（含直接伤害物品；历史战斗保留号；替换临时声） |
| 40001 | `combat_heavy_40001` 战斗·重击击杀 | Battle | 0.70 | 2 | 非言语正伤害造成击倒/击杀；范围同批只响一次 |
| 40002 | `combat_quip_40002` 战斗·嘴炮起手 | Battle | 0.50 | 3 | 言语类（嘴炮/阴阳怪气/骂街）攻击起手，独立于非言语链路 |
| 40003 | `combat_sting_40003` 战斗·嘴炮命中 | Battle | 0.50 | 3 | 言语类攻击命中/击倒；独立于非言语重击 |
| 30003 | `combat_win_30003` 战斗·胜利拳铃 | Battle | 0.70 | 1 | 战斗胜利结算（历史战斗保留号；替换临时声） |
| 30004 | `combat_lose_30004` 战斗·败北倒地 | Battle | 0.66 | 1 | 战斗失败结算（历史战斗保留号；替换临时声） |

规则补充：

- 已知纯 `Buff` / `Heal` 类行动（含纯治疗物品）不出拳击/命中音效；零伤害或已失效目标不触发命中音。
- 非言语伤害技能起手播 `30001`；非言语正伤害（含直接伤害物品）普通命中播 `30002`，造成击倒/击杀播 `40001`；范围伤害一批只响一次。
- 言语类攻击专属音已配置时独立走 `40002`（起手）与 `40003`（命中/击倒），不借用 `30001` / `30002` / `40001`；未配置时按上表回退。
- `30001`–`30004` 为历史战斗保留号：继续用于战斗起手、命中与结算，分类为 `Battle`，不要并入场景交互音或因编号区间改号。
- 通用交互成功默认用 `30005`；场景/对象有专门交互音配置时按专门配置优先。
- 11 条短音均为 44.1 kHz 单声道 PCM WAV，配置 `loop=0`、`preload=1`；音量按实际响度校准，UI 峰值低于战斗起手/命中，并为攻击+命中、言语叠层预留余量。
- 原有 `20002`、`20013`、任务、主菜单、对话、BGM 等条目均保持不变；旧编号 `20001` / `30001`–`30004` 未改号。

---

## 12. 环境底噪循环（2027-01-01 增补）

新增 5 条环境底噪，与 BGM **同时存在**，仅作很轻的背景铺底，**不改变 BGM**。资源位于 `Assets/Audio/SFX/Ambience/`，编号 60001–60005（分类 `Other`），均整段循环（`loop=1`）、`pitch=1`、`preload=0`、`maxInstances=1`。

| 编号 | 资源 / 显示名 | 场景 | 增益（`volume`） | 作者 · Freesound 原始页 |
|---|---|---|---|---|
| 60001 | `01_QuietRoom` 环境·安静房间 | 室内安静房间 | 0.075（−22.5 dB） | IENBA · [761024](https://freesound.org/people/IENBA/sounds/761024/) |
| 60002 | `02_VentRoom` 环境·室内通风 | 室内通风口 | 0.055（−25.2 dB） | Sauron974 · [273627](https://freesound.org/people/Sauron974/sounds/273627/) |
| 60003 | `03_RainWindow` 环境·窗外细雨 | 室内窗外细雨 | 0.055（−25.2 dB） | artemditkovsky · [860933](https://freesound.org/people/artemditkovsky/sounds/860933/) |
| 60004 | `04_WindCity` 环境·室外风与远城 | 室外风与远城 | 0.08（−21.9 dB） | kyles · [454072](https://freesound.org/people/kyles/sounds/454072/) |
| 60005 | `05_NightTraffic` 环境·夜城车流 | 室外夜城车流 | 0.065（−23.7 dB） | TRP · [572530](https://freesound.org/people/TRP/sounds/572530/) |

- **选择**：按 `CommonAudioConfig` 的 `sceneName + mapName` 匹配选择对应环境音（精确地图优先，`mapName` 留空为场景默认）。
- **渐变**：开始/切换/停止约 1.5 秒渐变；进入**主菜单**与**战斗**时环境音淡出。
- **音量**：受「音效音量」滑条控制（不受「音乐音量」滑条影响），BGM 保持原样同时播放。
- **增益**：表中 `volume` 为相对原素材的线性增益；素材已统一约 −22.5 LUFS，再乘该增益得到很轻的底噪，可按实际试听微调。
- **来源**：上表 5 条均为 Freesound **CC0 1.0** 录音（作者与原始页见上表）；素材由 Freesound **hq.mp3 高质量 MP3 预览**解码剪辑，**不是无损原录**，需要无损母带请到上表 Freesound 原始页获取。
- **导入设置**：保持立体声（`forceToMono=0`），Vorbis `quality 0.8`、`CompressedInMemory`（`loadType=1`）、`preloadAudioData=1`、`loadInBackground=0`；Addressables 地址为 `Assets/Audio/SFX/Ambience/<文件名去扩展名>`，标签 `audio_sfx`。
