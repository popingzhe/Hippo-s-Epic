# 《河马史诗》音效与 BGM 系统实施文档 V1.0

版本：V1.0（2026-12-24）

开发基线：Unity 2022.3.62f3，`dev` 分支，以 `origin/dev` 同步后的版本为准。

本方案覆盖 PDF 全部五项需求，以及本次讨论确定的地图音乐覆盖、角色音色与情绪变种设计。

---

## 一、总体架构

保留现有 `AudioManager`，扩展其功能，不另外建立一套管理器，不引入第三方音频框架。

```text
AudioManager（全局常驻）
│
├── AudioCatalog              音频资源配置库
├── AudioClipLoader           Addressables 加载与释放
├── AudioVolumeController     音量控制与持久化
│
├── BGMPlayer                 背景音乐播放器
│   └── SceneBGMController    场景、地图、战斗切换
│
├── SFXPlayer                 多音效并发播放
│   ├── UIAudioTrigger        通用 UI 音效
│   ├── InteractionAudio      交互音效
│   └── BattleAudio           战斗音效
│
└── DialogAudioPlayer         角色对话音效
    ├── CharacterSoundProfile 角色基础音色
    └── EmotionPreset         情绪表现预设
```

以上是职责划分，允许合并简单的辅助类，不强制每个模块都创建独立 GameObject。

### 技术选型

| 项目 | 实施方案 |
|---|---|
| 音频播放 | Unity 原生 AudioSource |
| 音量分组 | AudioMixer |
| 音频资源配置 | ScriptableObject |
| 音频资源加载 | Addressables |
| 业务数据配置 | 现有 Luban |
| 音量保存 | PlayerPrefs |
| 编辑器工具 | Unity EditorWindow |
| 全局访问 | 现有 ManagerRegistry |

**禁止事项：**

- 不得在不同业务模块中各自创建音频管理器。
- 不得通过每帧遍历场景寻找音频触发对象。
- 不得在业务代码中硬编码具体音频文件路径。
- 不得为了音效改变现有战斗、对话、交互的业务规则。
- 不得修改原始音频文件来实现片段截取。

---

## 二、资源目录与编号规范

### 2.1 目录结构

```text
Assets/
├── Audio/
│   ├── BGM/
│   ├── SFX/
│   │   ├── UI/
│   │   ├── Interaction/
│   │   ├── Battle/
│   │   └── Other/
│   ├── Dialog/
│   └── Mixer/
│       └── GameAudio.mixer
│
├── Configs/Audio/
│   ├── AudioCatalog.asset
│   ├── CommonAudioConfig.asset
│   ├── EmotionPresets.asset
│   └── CharacterProfiles/
│
├── Scripts/Manager/Audio/
│   └── 音频运行时辅助类
│
└── Editor/Audio/
    └── 音频编辑器及校验工具
```

原有 `Assets/Scripts/Manager/AudioManager.cs` 保留路径和 GUID。

### 2.2 音频编号

使用全局唯一的正整数编号。

| 编号区间 | 用途 |
|---|---|
| 10001–19999 | BGM |
| 20001–29999 | UI 音效 |
| 30001–39999 | 场景交互音效 |
| 40001–49999 | 战斗音效 |
| 50001–59999 | 角色对话音效 |
| 60001–69999 | 其他音效 |

特殊值：

- `0`：未配置或使用默认配置。
- `-1`：明确禁止播放，适用于支持覆盖的字段。
- 正整数：指定音频编号。

编号由编辑器自动分配，允许手动指定未占用的编号。删除资源后不自动复用旧编号，避免历史配置错误指向新素材。

编号区间用于管理，不得通过判断编号区间代替配置中的类型信息。

### 2.3 素材格式

| 项目 | 要求 |
|---|---|
| 推荐格式 | WAV PCM |
| 兼容格式 | OGG、MP3、FLAC、AIFF |
| 推荐采样率 | 44100 Hz、48000 Hz |
| 推荐 WAV 位深 | 16 bit、24 bit |
| BGM | 优先立体声 |
| 角色音效 | 优先单声道 |
| 短音效 | 优先预加载 |
| 长音乐 | 优先流式加载 |

---

## 三、音频资源管理

### 3.1 AudioCatalog

采用一个统一的 ScriptableObject 音频资源库。

单条配置至少包含：

| 字段 | 类型 | 说明 |
|---|---|---|
| id | int | 唯一编号 |
| displayName | string | 中文显示名称 |
| category | enum | 音频分类 |
| clip | AssetReference | 指向 AudioClip |
| volume | float | 基础音量，0～1 |
| pitch | float | 基础音调，默认 1 |
| startTime | float | 开始时间，单位秒 |
| endTime | float | 结束时间，0 表示原始结尾 |
| loop | bool | 是否循环 |
| preload | bool | 是否预加载 |
| maxInstances | int | 同一音效最大并发数 |
| remark | string | 策划备注 |

同一个 AudioClip 可以被多个编号引用，使用不同的时间片段、音量和音调。

### 3.2 Addressables

扩展 `Assets/Editor/AddressableAutoSetup.cs`。

新增音频资源目录注册：

- BGM 资源组：`AudioBGM`
- 普通音效资源组：`AudioSFX`
- 角色音效资源组：`AudioDialog`

音频配置库本身由 AudioManager 持有引用，音频文件通过 AssetReference 加载，避免配置库直接引用全部 AudioClip 导致启动时全部进入内存。

要求：

- 同一资源并发加载时复用加载请求。
- 持有有效的 Addressables handle。
- 播放中的资源不得提前释放。
- 不再使用且无需常驻的资源允许释放。
- 异步加载完成时检查请求是否仍然有效，避免切换地图后播放上一张地图的音乐。

---

## 四、播放与音量系统

### 4.1 双轨道设计

玩家只看到两个音量滑块。

```text
Master
├── BGM
└── SFX
    ├── UI
    ├── Interaction
    ├── Battle
    └── Dialog
```

内部可以细分混音组，但所有非 BGM 音效统一受 SFX 音量控制。

### 4.2 AudioManager 对外接口

以下为接口契约，不要求静态调用，沿用 ManagerRegistry 获取实例。

```csharp
PlayBGM(int audioId)
StopBGM()
PauseBGM()
ResumeBGM()

PlaySFX(int audioId)
PlayUI(int audioId)

SetBGMVolume(float volume)
SetSFXVolume(float volume)

GetBGMVolume()
GetSFXVolume()
```

同时提供可指定播放参数、可停止单个播放实例的接口，供角色对话和循环音效使用。

原字符串接口在调用点迁移完成前保持兼容，不能直接删除造成编译错误。

### 4.3 播放规则

- BGM 同一时刻只允许一首音乐实际发声。
- 重复请求正在播放的同一编号不重新开始。
- 普通音效允许重叠播放。
- 音效使用可复用 AudioSource 池，禁止每次播放都创建和销毁 GameObject。
- 不同播放实例的音调、音量、片段和停止操作相互独立。
- 播放池耗尽时优先处理低优先级普通音效，不得抢占 BGM。
- 找不到音频编号时安全跳过并输出可定位的警告，避免重复刷屏。

### 4.4 片段播放

必须支持：

```text
原始文件：0 ────────────────── 10 秒
选中片段：      2 ───── 5 秒
实际播放：      仅播放 2～5 秒
```

- 循环时从选定片段的结束位置返回开始位置。
- 不允许循环到原始文件的开头。
- 音调变化后必须正确处理实际播放时长。
- 使用音频时间或 DSP 时间控制，不依靠受 `Time.timeScale` 影响的普通延时协程。
- 不能仅依赖 `PlayOneShot` 实现全部需求。

### 4.5 音量持久化

使用：

```text
Audio.BGMVolume
Audio.SFXVolume
```

两个 PlayerPrefs 键。

默认音量均为 1，取值范围 0～1。

滑块调整实时生效，关闭设置面板时保存，重新启动时恢复。音量为 0 时真正静音。

不得写入角色 `save.json`，不得因重新开始游戏而重置音量。

---

## 五、可视化音频编辑器

Unity 菜单入口：

```text
Tools → 音频管理器
```

### 5.1 编辑器布局

```text
┌──────────────────────────────────────────────────┐
│ 导入素材  批量导入  新增配置  检查错误  搜索       │
├──────────────────┬───────────────────────────────┤
│ 分类与音频列表    │ 编号、名称、类型、资源          │
│                  │                               │
│ BGM              │       音频波形预览             │
│ UI               │ ────┃██████████┃────────     │
│ 交互             │     开始       结束            │
│ 战斗             │                               │
│ 角色             │ 开始时间 / 结束时间             │
│ 其他             │ 音量 / 音调 / 循环             │
│                  │                               │
│                  │ 试听  停止  重置  保存          │
└──────────────────┴───────────────────────────────┘
```

### 5.2 必须实现的功能

- 单个、批量导入素材。
- 自动生成编号。
- 按编号、名称、分类搜索。
- 音频波形显示。
- 鼠标拖动开始、结束边界。
- 手动填写精确秒数。
- 选中片段高亮。
- 试听选中片段、停止试听、循环试听。
- 调整音量、音调。
- 复制已有配置并分配新编号。
- 保存、撤销、恢复默认片段。
- 情绪预设编辑与试听。
- 关闭窗口后停止试听，释放预览资源。

### 5.3 数据校验

至少检查：

- 编号重复。
- 素材丢失。
- Addressables 引用无效。
- 开始时间大于或等于结束时间。
- 片段超出原始文件长度。
- 类型与用途不匹配。
- 业务表引用不存在的音频编号。
- 删除仍被引用的配置。

波形读取要兼容流式音乐，不能为了显示波形，永久修改正式资源的导入设置。

---

## 六、场景与地图 BGM

**采用场景默认音乐＋地图单独覆盖。**

### 6.1 配置位置

| 配置位置 | 字段 | 作用 |
|---|---|---|
| `scene.xlsx` | `bgmId`（已有） | 场景默认音乐 |
| `Map.cs` | `bgmOverrideId`（新增） | 当前地图音乐覆盖 |
| `Scene_Battle` 对应场景表记录 | `bgmId` | 战斗音乐 |
| `Scene_Init` 对应场景表记录 | `bgmId` | 主菜单音乐 |

地图覆盖规则：

```text
bgmOverrideId > 0    使用指定音乐
bgmOverrideId = 0    继承场景默认音乐
bgmOverrideId = -1   当前地图静音
```

场景表的 `bgmId=0` 表示该场景无默认音乐。

例如：

| 场景 | 地图 | 默认音乐 | 地图覆盖 | 最终音乐 |
|---|---|---:|---:|---:|
| Scene_Staff_Lounge | Staff Lounge | 10001 | 0 | 10001 |
| Scene_Staff_Lounge | Out_Side_Gym | 10001 | 0 | 10001 |
| Scene_Staff_Lounge | Underground Boxing Gym | 10001 | 10002 | 10002 |

以上编号仅用于说明规则。

### 6.2 场景表整理

当前工程实际存在 9 个正式场景，现有场景表缺少以下记录，补齐时建议使用：

| ID | 场景名 |
|---:|---|
| 4 | Scene_Battle |
| 5 | Scene_Doomed_Hospital |
| 6 | Scene_Init |
| 7 | Scene_Outer_City |
| 8 | Scene_Punk_City |
| 9 | Scene_Sewer |
| 10 | Temple |

**保留原有 ID 1、2、3，不允许重新编号。**

特别注意：原 ID 2 的 `Scene_Underground_Boxing_Gym` 虽然已不对应独立的 Unity 场景，但是 `entity` 表中仍有两个实体引用它，不能直接删除。保留为兼容记录，实际地下拳馆通过地图覆盖配置音乐。

原有 `SceneEntityTablesTests.cs:45` 将场景数量写死为 3，需要同步调整为校验必要记录和引用完整性，而非继续固定旧数量。

### 6.3 切换行为

| 行为 | 音乐处理 |
|---|---|
| 进入主菜单 | 播放主菜单音乐 |
| 进入探索地图 | 解析场景和地图配置 |
| 同场景切地图 | 重新解析最终音乐编号 |
| 跨场景切地图 | 目标地图就绪后解析 |
| 相同音乐编号 | 保持播放进度 |
| 不同音乐编号 | 旧音乐淡出 → 新音乐淡入 |
| 进入对话 | 保持当前音乐 |
| 打开背包、任务、设置 | 保持当前音乐 |
| 进入战斗 | 记录原音乐和进度，切换战斗音乐 |
| 战斗结束 | 返回原地图，恢复对应音乐和进度 |

淡出、淡入时间默认分别为 0.3 秒，可配置。不得使用两首音乐同时发声的交叉淡化方案。

### 6.4 接线位置

重点修改：

- `Launcher/MainMenuState.cs:19`
- `Launcher/GameplayState.cs:26`
- `Launcher/GameApp.cs:372-389`
- `Launcher/GameApp.cs:442-465`
- `Launcher/GameApp.cs:551-583`
- `Level2D/Map/MapManager.cs:142-175`
- `Level2D/Map/Map.cs`

其中 `MapManager.LoadMap()` 是地图加载成功后的统一入口，应在这里发出地图切换完成事件。

**不能只在 SceneController 中处理音乐。** 同场景地图切换不会经过场景加载。

还要处理当前战斗返回仅记录场景名的问题：进入战斗时记录实际地图标识，返回时恢复原地图，音乐根据恢复后的地图决定，避免从地下拳馆打完战斗却播放休息室音乐。

---

## 七、通用操作音效

新增 `CommonAudioConfig.asset`，统一管理通用事件对应的音频编号。

| 事件 | 触发时机 |
|---|---|
| ButtonClick | 有效按钮点击 |
| PanelOpen | 面板实际打开 |
| PanelClose | 面板实际关闭 |
| Interact | 有效交互 |
| Pickup | 获得物品 |
| GainBuff | 获得 Buff |
| Consume | 使用物品 |
| Teleport | 执行传送 |
| BattleAttack | 发动攻击 |
| BattleHit | 实际命中 |
| BattleWin | 战斗胜利 |
| BattleLose | 战斗失败 |

全部允许不配置。

### 7.1 UI 音效

统一实现 `UIAudioTrigger`。

- 普通按钮自动使用默认点击音效。
- 支持按钮单独覆盖音效。
- 支持关闭指定按钮的默认音效。
- 兼容运行时创建的按钮和对象复用。
- 兼容鼠标点击及键盘确认。
- 不得因重复打开面板导致重复注册。
- 不得破坏原按钮监听器。

注意现有多个 UI 脚本使用 `RemoveAllListeners()`，不能简单在所有按钮初始化时追加监听，然后假定永远有效。

### 7.2 交互音效

在 `SceneInteractionConfig.cs` 的 `ButtonOption` 中新增：

```csharp
public int sfxOverrideId;
```

同步修改：

- `Level2D/Editor/ButtonOptionDrawer.cs`
- `Level2D/Interactable/Interactable.cs`

配置必须在现有 Inspector 中直接可见，不能只新增 C# 字段。

优先级：

```text
按钮指定音效
    ↓
对应交互类型默认音效
    ↓
通用交互音效
    ↓
无音效
```

一次交互只能按该优先级选择一个主操作音效，不能普通点击声、交互声、特殊覆盖声全部重复播放。

条件不满足、交互失败、按钮不可用时不播放成功音效。

### 7.3 战斗音效

结合现有 `BattlePresenter` 和战斗事件接入。

- 攻击音效与攻击演出启动对齐。
- 命中音效与 `ResolvePendingHits()` 的实际结算时刻对齐。
- 必须考虑现有技能 `hitdelay`。
- 范围攻击避免多个完全相同的命中音效在同一时刻叠加造成爆音。
- 不改动战斗伤害计算、AP 消耗、行动顺序。

首版先完成通用战斗音效，不强制扩展每个技能的独立音效配置。

---

## 八、角色对话音效与情绪系统

**本项目不做完整台词配音。采用角色基础音色＋情绪参数变种＋特殊台词覆盖。**

这是本次需求的重要部分，不能简化为每句对话播放一次普通音效。

### 8.1 角色基础音色

在 `person.xlsx` 新增：

| 字段 | 类型 | 说明 |
|---|---|---|
| dialogSoundProfileId | int | 角色对话音色配置编号，0 为无 |

每个角色对应一份 `CharacterSoundProfile`。

配置内容：

- 配置编号、名称。
- 基础音效编号列表。
- 默认音量。
- 默认音调。
- 基础播放间隔。
- 情绪名称映射。
- 特殊情绪替换音效列表。
- 是否避免连续重复同一个音效。

允许多个角色复用同一份音色配置。

### 8.2 情绪预设

新增 `EmotionPresets.asset`。

以下为首版可调初始值，并非最终听感定稿。

| 情绪 | 间隔倍率 | 音调倍率 | 音量倍率 | 节奏随机幅度 |
|---|---:|---:|---:|---:|
| 普通 | 1.0 | 1.0 | 1.0 | 10% |
| 愤怒 | 0.6 | 1.1 | 1.2 | 5% |
| 思考 | 2.0 | 0.85 | 0.8 | 20% |
| 紧张 | 0.8 | 1.15 | 0.9 | 40% |
| 疑惑 | 1.2 | 1.05 | 1.0 | 15% |
| 虚弱 | 1.8 | 0.85 | 0.6 | 25% |
| 兴奋 | 0.7 | 1.2 | 1.1 | 10% |
| 悲伤 | 1.5 | 0.9 | 0.75 | 15% |

同时支持：

- 音调随机幅度。
- 音量随机幅度。
- 句末音调变化曲线。
- 句末音量变化曲线。
- 标点停顿倍率。
- 特殊音效替换。

倍率以角色自身的基础参数为基准，不能把所有角色变成相同的节奏和音色。

### 8.3 自动匹配现有表情

现有 `dialogcontent.xlsx` 已有 `statename1`、`statename2`。

首版映射：

| 动画状态 | 默认情绪 |
|---|---|
| idle | 普通 |
| talk | 普通 |
| talk2 | 普通 |
| angry | 愤怒 |
| think1 | 思考 |
| 其他未配置状态 | 普通 |

映射由配置管理，不硬编码在播放逻辑里。

### 8.4 特殊台词覆盖

在 `dialogcontent.xlsx` 新增：

| 字段 | 类型 | 说明 |
|---|---|---|
| emotionOverride | string | 强制情绪，空则自动匹配 |
| dialogSfxOverride | int | 0 自动、-1 静音、正整数指定特殊音效 |

特殊音效用于大笑、叹气、惨叫等表现，指定时播放一次，替代该句的常规节奏音效。

正常的情绪变化不需要策划逐句配置。

### 8.5 播放流程

```text
开始显示一条台词
       ↓
判断当前说话人
       ↓
检查静音及特殊音效覆盖
       ↓
获取当前角色的基础音色
       ↓
手动情绪覆盖 / 自动匹配表情
       ↓
结合文字显示进度触发音效
       ↓
台词结束、切换或跳过
       ↓
停止后续触发并清理当前播放实例
```

### 8.6 打字机联动

接入现有：

- `Gen/DialogManager.cs`
- `UI/DialogSystem/DialogManagerUI.cs`
- `UI/DialogSystem/TypewriterEffect.cs`
- `UI/DialogSystem/DialogWindow.cs`

要求：

1. 只有当前说话角色发声。
2. 旁白默认不发声。
3. 文字显示时根据播放间隔触发，不要求每个字符都播放。
4. 空格、换行和富文本标签不触发音效。
5. 逗号、句号、省略号等产生不同程度的停顿。
6. 快速跳过时不得在同一帧集中补播。
7. 下一句开始时停止上一句的对话音效。
8. 关闭对话窗口时清理音效及未完成的加载请求。
9. 对话音效的随机数不得影响战斗及其他游戏逻辑的随机序列。
10. 未开启打字机效果时，默认在句首触发一次简短音效。

**特别注意事件顺序：**

现有 `DialogManager.cs:260` 先发送 `OnContent`，到第 274–278 行才发送角色表情事件。

因此不能简单订阅 `OnEmotion` 后读取缓存，否则可能使用上一句的情绪。

应在当前内容出队时，一次性解析本句的说话人、表情和音效覆盖信息，传给表现层。保留现有事件兼容性，避免破坏角色显示和对话测试脚本。

`Gen` 程序集只负责提供数据与事件，不得反向引用 AudioManager。

---

## 九、游戏内设置菜单

使用现有 UIManager 窗口框架。

新增：

```text
Assets/Scripts/UI/Windows/AudioSettingsPanel.cs
Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab
```

菜单至少包含：

```text
音乐音量    ━━━━━━━●━━━  70%
音效音量    ━━━━━━━━━●━  90%

              [关闭]
```

接入：

- 主菜单设置入口。
- 游戏内 `MainPanelController.OnClickSetting()`。
- `UIWindowRegistry` 窗口注册。
- Addressables 资源注册。

`MainPanelController.cs:91-93` 当前设置按钮回调为空，可直接接线。

不重新设计用户现有 UI 布局。新增面板采用独立预制体，控件引用公开到 Inspector，方便后续自行调整外观。

新增注册项后同步维护 `InteractableOpenUITests.cs` 中现有窗口注册表的回归断言。

---

## 十、开发阶段与验收标准

按依赖顺序实施，每阶段完成后进行验证。

| 阶段 | 工作内容 | 验收标准 |
|---|---|---|
| P0 | 同步基线、检查工作区 | 确认 SHA、没有覆盖现有工作 |
| P1 | 音频库、编号、加载与播放池 | 编号调用、并发、片段、释放正确 |
| P2 | AudioMixer 与音量持久化 | 两轨独立调节，重启保留 |
| P3 | 可视化音频编辑器 | 导入、波形、拖拽、试听、保存可用 |
| P4 | 场景与地图音乐 | 同图、跨图、战斗往返正确 |
| P5 | 通用操作音效 | UI、交互、战斗有效触发且不重复 |
| P6 | 对话音色与情绪 | 多角色、情绪变化、特殊覆盖、跳过正确 |
| P7 | 设置菜单 | 两个入口可打开、调节、关闭 |
| P8 | 完整实机回归 | 逐项验证，提交验收报告 |

### 必测场景

- [ ] 同时播放多个普通音效，BGM 不受影响。
- [ ] 关闭音乐音量，音效仍然正常。
- [ ] 关闭音效音量，角色声音与按钮音效全部静音。
- [ ] 同一文件的多个不同片段可以独立播放。
- [ ] 循环片段不越界。
- [ ] 相同 BGM 切图不从头开始。
- [ ] 员工休息室 → 地下拳馆 → 员工休息室。
- [ ] 跨场景地图切换。
- [ ] 地下拳馆 → 战斗 → 返回地下拳馆。
- [ ] 连续进入两次战斗。
- [ ] 打开、关闭背包期间不影响音乐。
- [ ] 快速连续切换地图，不出现旧音乐延迟覆盖新音乐。
- [ ] UI 按钮重复打开后不重复播放。
- [ ] 交互失败不播放成功音效。
- [ ] 角色基础音色能够区分。
- [ ] 同一角色不同情绪具有可听辨的区别。
- [ ] 说话人和旁听者同时改变表情时，仅说话人发声。
- [ ] 快速跳过、连续对话、关闭窗口没有残留声音。
- [ ] 音频配置缺失时游戏业务正常运行。
- [ ] 场景切换后只有一个有效 AudioListener。
- [ ] 连续切换后音源池和资源句柄数量不会无限增长。
- [ ] 编辑器保存后重新打开配置仍然正确。

---

## 十一、实施纪律与交付

### 配表

本次确定涉及：

```text
DataTables/Datas/scene.xlsx
DataTables/Datas/person.xlsx
DataTables/Datas/dialogcontent.xlsx
```

按源表实际表头修改，生成对应 C#、bin、json，并保留原有数据。

Luban 生成前必须备份：

```text
LubanData.Gen.asmdef
DialogManager.cs
SpeakerSide.cs
OptionInfo.cs
```

特别是本次 `DialogManager.cs` 本身也要修改，恢复时不能误用未修改的旧备份。

### 验证

- 每项新规则先建立失败测试，再实现并验证通过。
- 使用项目对应版本 Unity 编译。
- 检查 `Manager.dll`、`LubanData.Gen.dll`、`Assembly-CSharp.dll` 等实际目标程序集。
- Unity Console 无新增错误，最终验收要求零错误。
- 既有测试中存在 `SaveManager.Instance.ClearSave()`，禁止在用户真实存档环境直接运行这类破坏性测试。
- `Scene_Battle.unity` 当前未发现 AudioListener，必须验证并解决实际音频接收问题。

### 音频素材

当前仓库尚无正式音频素材，**不阻塞系统开发**。使用用户提供或已授权的素材进行实际播放验收；缺少素材时明确标注未完成的听感验收，不得把接口调用成功等同于实际声音正常。

### 最终交付

```text
Docs/音效与BGM系统实施方案.md
Docs/音效与BGM系统使用说明.md
Docs/音效与BGM系统验收报告.md
```

使用说明面向策划，重点写清如何导入、裁剪、配置编号、设置地图音乐、配置角色音色与情绪。

---
