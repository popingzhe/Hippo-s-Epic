# 《河马史诗》音效与 BGM 系统 · 验收报告

日期：2026-12-27
基线：`origin/dev` 74afc74（`/root/Hippo-s-Epic`，Unity 2022.3.62f3）
配套：`Docs/音效与BGM系统实施方案.md`、`Docs/音效与BGM系统使用说明.md`

> 说明：本次验收以**自动化**（EditMode 测试 + 隔离副本 `play_iso` 的 PlayMode 流程探针）为主。
> 正式音频素材尚未入库（`AudioCatalog` 为空、`TbPerson.DialogSoundProfileId` 全 0），
> 因此**「听感/真实素材混音」类验收未完成**，本报告按要求如实标注，不拿「调用成功」当「声音正常」。

---

## 一、结论摘要

| 阶段 | 内容 | 结论 |
|---|---|---|
| P0–P4 | 基线/同步、音频库与编号、加载与播放池、音量与持久化、编辑器窗口、场景与地图 BGM | 通过（EditMode + iso PlayMode 探针） |
| P5 | 通用 UI / 交互 / 战斗音效 | 通过（EditMode + iso PlayMode 探针） |
| P6 | 角色对话音色与情绪、打字机联动 | 通过（真实 DialogWindow → DialogManagerUI → TypewriterEffect → AudioManager → Mixer 录音验收，见 §三 3.3） |
| P7 | 设置面板（两入口、双滑条、重启保留） | 通过（prefab/Addressable/主菜单入口/测试） |
| P8 | 22 项必测场景 | 21 项 ✅ 有实测证据；1 项 ⚠️（#16 情绪可听辨，见 §四） |

**最终状态（`8a3d792`）**：P0–P7 通过；P8 21✅/1⚠️（#16 只差用户人耳确认）；AudioCatalog 86 条与角色音色对应已核（§五 2）。

**#16 最终结论：需用户实际听验** —— 自动化只能给量化指标（v2：freqRatio 1.224、8 tick、rmsRatio 1.005），听感判据（「同一角色不同情绪能听出区别」）必须以人耳为准：请听 `current_8a3d792_v2/cur_1003004_52_angry.wav` 与 `cur_1003004_52_normal.wav`。

---

## 二、本轮新增/修复（提交前）

1. **UIManager 并发**（提交前必修）
   - 同资源并发：`_inflightHandles` 改按请求版本登记（红测 `UIManagerSameAssetConcurrentLoadsTests` 期望 `1` 实得 `0` → 修后通过）。
   - 双重取消 G2：新增 `UIManagerLoadRequestTests.DoubleCancel_OldRequestActuallyExits_DoesNotReviveNewRequest`（真正推进旧协程退出，断言 B 的取消不被撤销、在途登记归零）。
   - 互斥组按**发起顺序**裁决：`Open<T>` 一发起即作废同组在途请求（不再「谁先加载完谁赢」）；加载完成只关已显示的旧窗，加载失败不误关。红→绿：`ExclusiveGroup_LaterRequestWins_*` 两条先红后绿，另有 `ExclusiveGroup_LoadFailure_DoesNotCloseOpenPeer`。
2. **P6 验收用例**（`DialogVoiceAcceptanceTests`，3/3）
   - `1003004/55`：首 100ms 帧只显示「…」且静音（`FirstVisibleChar=false`、`TickVoice=false`），省略号停顿 0.30s 后显示「拳」并触发首字声、当帧不重复 Tick。
   - `1003004/52、58`（教练愤怒）：`punctuationPauseScale=1.5` → 逗号 0.18s、句号 0.375s；整句可显示完。
3. **P7**：`Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab`（双 Slider + 关闭按钮 + 引用已绑）、Addressable 地址 `Assets/Prefabs/UI/Global/AudioSettingsPanel`、主菜单入口（新）：`PunchMenuController` 的 `PunchMenuModule(action==Settings)` → 点击 → `MainMenuPanel.ExecuteAction(Settings)` → `OnClickSettings` → `ui.Open<AudioSettingsPanel>()`（旧 ButtonSettings 已废弃）；`AudioSettingsPanelAssetTests` 2/2。标签与滑条重叠修复：滑条中心 x 0→40（左边界 120→160，文字右界 144 留 16 间距）+ `AudioSettingsPanelLayoutTests`（先红后绿）。 iso 新菜单 PlayMode 验收（`PlayModeMainMenuSettingsTests`，已同步主仓新版菜单/依赖）：真实 UGUI 点击 Settings 模块（alpha 重叠 → 网格取样 RaycastAll 首命中=设置）→ AudioSettingsPanel 打开；滑条回显 1/1 且 anchoredPosition.x=40（=主仓）；设 0.25/0.65 → AudioManager 与 PlayerPrefs（Audio.BGMVolume/Audio.SFXVolume）一致；点 closeButton → 面板关；再点 Settings → 滑条回显 0.25/0.65（持久化）→ 还原 1/1。 **关闭保存**：`AudioSettingsPanel.OnClose → AudioManager.SaveVolumeSettings()`（PlayerPrefs.Save；此前 SetFloat 只写内存没人 Save）。**HUD 入口 + 滑条拖动验收**（`PlayModeHudSettingsTests`）：`MainPanelController._btnSetting`（btnsetting）真实 UGUI 点击（sp 592.65,426.94）→ 面板开 → 真拖 bgm 滑条（pointerDown→beginDrag→drag×6→endDrag）1→0.2889、AudioManager/PlayerPrefs 同步 → closeButton → 关 → 清内存音量后 `LoadVolumePrefs()`（Awake 同一函数）读回 0.2889 → 还原 1/1。
4. **关闭 `debugEnableBattleTest`**：`Scene_Init.unity` 里 `debugEnableBattleTest: 1 → 0`。
5. **P6 录音验收发现并修复的真实发声缺陷**：`TypewriterEffect.EnsureCharCache` 用 TMP `characterInfo[i].isVisible` 判「可见字符」，但该值受 `maxVisibleCharacters` 控制（`Play()` 刚把它置 0 → 首帧全是 false），导致 `FirstVisibleTriggered` 永不成立、`OnFirstVisibleChar` 永不回调、**真实运行时对话完全不出声**（确定性单测因直接传 `visible` 数组覆盖不到）。改为按字符判断（排除空白/零宽/控制符）。
   - 修前：真实链录音 `req50001=0`、WAV peak=0；修后（`b683995` 运行时代码 + 此修）正常发声并录到 0.364 峰值。
   - 另：iso 测试音库 50001/50002 `preload=0` 时首次发声有 ~85ms 加载延迟（143ms），`preload=1` 后降到 ~58ms（DSP 缓冲量级）。正式配置应给对话音色勾 `preload`。
6. **标点停顿期间仍在发声（录音复核发现）**：`Step` 只在停顿时禁止后续 `Tick`，但此前已 `PlayScheduled(dsp+50ms)` 的音效会在停顿里才起播。
   - 修：`TypewriterStepResult.PauseStarted` → `DialogVoiceService.OnPunctuationPause()`，只停本句播放实例（保留本句节奏状态，不调 `EndLine`，不影响其它音效）。
   - iso 红测：修前 10 个停顿窗口最差 RMS **0.2514**（52 第一逗号 0.2062、58 第三逗号 0.2317），修后全部 **0.0000**；录音测试同时补了 `peak>0.05` 的真实声音断言（此前 WAV peak=0 也能 Pass）。
7. **短句首字被同帧/近邻停顿吞掉（gpt 复核发现）**：首字声先 `PlayScheduled(dsp+50ms)`，若标点停顿在 50ms 内到来，`OnPunctuationPause` 会把还没起播的首字声一起 stop → 短句整句无声。
   - 修：`AudioManager.PlaySFX(..., float leadSeconds = 0.05f)`（`leadSeconds<=0` 走 `AudioSource.Play()` 立即起播、跳过 50ms 调度 lead）。
   - **第一版让「首字声」豁免停顿停声被 gpt 实测否掉**：停顿开始后还响 76–90ms（`_firstCharPlaybacks` 豁免 + 测试跳过停顿开头 160ms）。**已撤销豁免**：`OnPunctuationPause()` 连首字声一起 `StopLinePlaybacks()` 全停（首字在停顿前已响 33–66ms）。
   - iso 红测 `PlayModeDialogShortLineRecordingTests`（1003001/40「哦哟！」、1003005/75「好吧。」、1001001/4「嘿，光屁股…」）**收紧断言**（停顿窗口从 +40ms 起算 RMS<0.02，不再跳过前 160ms）：红 1003001_40 停顿期间 **rms 0.0326** → 绿 **worstPauseRms 0.0000**（三条）；停顿前 preRms ≈0.10–0.20（每次随机音量）、prePeak 0.35–0.36（首字出声）；结束后 tailRms 0.0000。
8. **PlayMode 串跑失败的根因（gpt 发现的 3 个音频失败）**：
   - `AddressablesAudioClipLoad` 用 `AssetReference.LoadAssetAsync()`：该 API 释放前只能调一次，场景重载/新建 loader 再加载会打 Error「Attempting to load AssetReference that has already been loaded」+ 无效句柄异常。改为 `Addressables.LoadAssetAsync<AudioClip>(reference)`（key 形式，可重复加载）。iso 回归 `PlayModeAudioClipLoaderReloadTests`（先红后绿）。
   - 更底层：`GameApp` 是 DontDestroyOnLoad，上一轮探针结束停在 GameplayState，下一次 `LoadScene(Scene_Init)` 后永远等不到 `MainMenuState` → 探针串跑超时。`PlayFlowProbe` 开头加「自愈」：若当前不是 MainMenuState 先 `GoMainMenu()` 等回主菜单再继续。
   - 结果（无新测试时 37 条全量）：**30 通过 / 7 失败**——3 个音频失败中 2 个转绿（CommonAudio、DialogRecording），剩 6 条背包/任务历史配置不一致 + SceneBgmFlow 仍 BGM 置 0 超时（未修完，见 §五）。
9. **PlayMode 串跑残余污染（本轮修完）**：
   - 根因：3 个自建 `DataTableManager`/`AudioManager` 的 iso 用例（`PlayModeBattleSfxTests`、`PlayModeBattleItemTests`、`PlayModeDialogVoiceTests`）在 TearDown 里 `ManagerRegistry.Unregister<…>()`，把 GameApp 注册的真管理器清掉 → 之后探针类用例 `ManagerRegistry.TryGet<DataTableManager>/<AudioManager>` 失败 → `SceneBgmController.Lookup` 得 0 → 报 `TIMEOUT: BGM 10001 @ Staff Lounge bgm=0`（超时诊断 `dtm=False audio=False`）；另 `play_iso` 存档 save.json 残留 1 个鞭炮（item 12），`PlayModeBattleItemTests.Firecracker_ItemRemovedFromBag` 的 AddItem 后变 2 → 用 1 剩 1 误红。
   - 修：三个 fixture Setup 先保存旧值，TearDown 恢复原管理器而不是 Unregister（`PlayModeDialogVoiceTests` 同时恢复 `ManagerRegistry.SetTables`）；`PlayModeBattleItemTests` Setup 加 `BagManager.Instance.Clear()`。`PlayFlowProbe.Wait` 超时消息加诊断（dtm/tables/lookup/audio）。
   - 结果（39 条全量，含 2 条新测试）：**33 通过 / 6 失败**，6 条全是背包/任务历史配置不一致（同 gpt 判定，登记不改），**无超时**。
10. **100ms 卡顿帧同帧冲突（gpt 复核发现）**：`TypewriterPacing.Step` 在 100ms 帧（cps=30 → 一帧 3 字）下，「哦哟！」「好吧。」「嘿，光屁股…」都会同一帧返回 `FirstVisibleChar=true` + `PauseStarted=true` → 同帧起播即被停声。
   - 修：`Step` 增加 `pauseAt`；当 `firstVisibleThisFrame && pauseSeconds>0` 时**把该标点推迟到下一帧**：本帧 `Target=pauseAt`（只显示到标点前）、`PauseStarted=false`；下一帧再显示标点并正常进入停顿。
   - EditMode 新用例 `StutterFrame100ms_FirstCharAndPunctuationSameFrame_PunctuationDeferredToNextFrame`（三条台词各验证：首帧只到标点前且不进停顿、下一帧 PauseStarted 且 Target=标点+1、首字只触发一次）→ DialogVoiceAcceptanceTests 4/4。
   - 受控 100ms 帧录音（iso 用 `Thread.Sleep(100)` 造 100ms 帧）：时间轴已看到 2→3 两帧（推迟生效）。**结果 flaky**：dbg15 绿（preRms 0.1043、pauseRms 0、tailRms 0），green16 红（preRms 0.0000），两次状态相同（ld50001=1 rc=1、PlaySFX 返回有效句柄）→ 疑 batchmode 下 Sleep 阻塞音频泵导致该 100ms 窗口有时不渲染，待 gpt 意见。

---

## 三、测试统计

### EditMode（全量，主仓）

| 指标 | 数值 |
|---|---|
| 总用例 | 479 |
| 通过 | 408 |
| 失败 | 71（**历史遗留失败集**，与本次改动无关；其中 `InteractableOpenUITests.InvalidWindow_*` 为 untitled-scene 顺序问题） |

音频相关 fixture（均通过）：`AudioCatalogTests`、`AudioCatalogIdTests`、`AudioClipLoaderTests`、`AudioLoopPlanTests`、`AudioManagerTests`、`AudioMixerAssetTests`、`AudioWaveformUtilTests`、`CommonAudioTests`、`CharacterSoundProfileTests`、`DialogVoicePlayerTests`（13/13）、`DialogVoiceAcceptanceTests`（3/3）、`SceneInteractionAudioTests`、`SceneBgmTests`、`SceneEntityTablesTests`、`UIManager*`（14/14）、`AudioSettingsPanelAssetTests`（2/2）、`AudioSettingsPanelLayoutTests`（1/1）、`MainMenuLayoutTests`（1/1）。

### PlayMode（隔离副本 `play_iso`，companyName=HippoIsoTest，测试编号不进正式配置）

| 用例 | 结果 |
|---|---|
| `PlayModeSceneBgmFlowTests.FullChain_StaffLounge_Gym_Battle_Return`（PlayFlowProbe 真实流程） | 1/1 |
| `PlayModeCommonAudioTests.P51_RealLoadedButtons_And_RealPlayback` | 1/1 |
| `PlayModeBattleSfxTests.Attack_Hit_Win_Lose_SoundIds` | 1/1 |
| `PlayModeBuffTipAudioTests.BuffTip_RealGainBuffNode_...` | 1/1 |
| `PlayModeDialogVoiceTests`（1001004 / 1003004 全台词） | 2/2 |
| `PlayModeAudioCaptureProbeTests`（`OnAudioFilterRead` 在 batchmode 能收到混音样本：captured=29696, maxAbs=0.3536） | 1/1（探针） |
| `PlayModeDialogRecordingTests.RealDialog1003004_RecordAudio_Timeline`（真实 DialogWindow→DialogManagerUI→TypewriterEffect→AudioManager→Mixer 录音，WAV + 逐帧时间轴） | 1/1（验收证据） |
| `PlayModeDialogShortLineRecordingTests`（1003001/40、1003005/75、1001001/4 短句：停顿前 preRms≈0.1–0.2 首字出声、停顿 RMS 0.0000、结束不补响） | 1/1（验收证据） |
| `PlayModeAudioClipLoaderReloadTests`（ReleaseAll 后新 loader 再 PreloadAll，AssetReference 重复加载不报错） | 1/1（回归） |

### 其它已验证的量化证据

- 隔离副本真实台词 1001004/1003004（**旧配置 ca628d1**）：河马 18 次、教练 33 次、旁白 0 次；河马→50001、教练→50002（现河马已换 50055–50066 打字机）。
- 打字机：123 条台词多帧率重放异常 0；标点组合 2232 组通过。
- `PlayFlowProbe`：同号续播进度不从头、战斗往返恢复进度、连续两次战斗引用不增长、多次切场景 `AudioListener==1`。

### 3.3 P6 真实混音录音验收（iso，`PlayModeDialogRecordingTests`）

> **版本说明**：本节录音是 `ca628d1` 时期（按时间+情绪间隔倍率发声、标点硬停）的 **旧实现**证据；当前 `8a3d792` 文字驱动实现（`baseInterval` 最短间隔、标点不再硬停、`intervalScale/rhythmRandom` 不生效）的新录音见 §四 #15/#16 与 `/root/sw_work/hoppi_p6_recording/current_8a3d792/`。

链路：`PlayFlowProbe` 进 GameplayState → `UIManager.Open<DialogWindow>(1003004)` → `DialogManagerUI.OnContent`
→ `TypewriterEffect` → `DialogVoiceService/DialogVoicePlayer` → `AudioManager.PlaySFX` → `AudioMixer`
→ 唯一 `AudioListener` 上的 `OnAudioFilterRead` 录混音（BGM 音量置 0）。
人物音色（**旧配置 ca628d1**）：正式表已配（person：河马 1 / 教练 2；CharacterSoundProfile 50001/50002，`f21206d`；现河马 profile1=50055–50066）；本录音走 iso 测试库 `voice_hippo_low.wav` / `voice_coach_high.wav`（peak 0.5），测试时内存把两人 profileId 设为 1/2。

产物：`dialog_1003004_rec.wav`（48kHz mono，14.34s，peak 0.364）+ `dialog_1003004_timeline.tsv`（**27,802 帧**逐帧 `maxVisibleCharacters/IsTyping/内容序号/dspTime`；首字声改 lead=0 之后的新录音）。

| 内容 | 实测 | 期望 |
|---|---|---|
| 52（sortid 2，教练愤怒） | 逗号停顿时长 0.214s（扣 1 字间隔 0.033 后 0.181）、句末停顿 0.376 | 0.12×1.5=0.18、0.25×1.5=0.375 |
| 58（sortid 7，教练愤怒） | 3 处逗号 0.181/0.181/0.181、句末 0.375；`CurrentPunctuationPauseScale=1.5` | 同上 |
| 55（sortid 4，河马普通） | 内容起 0–100ms `rms=0.0`、`visible=1`（「…」）持续 0.334s（0.30+0.033）；变 2（「拳」）**当帧起播**（lead=0；实测首个有声样本 -6.7ms，在采样对齐误差内），此前全程无声；peak 0.326 | 首 100ms 只显示「…」且静音，显「拳」后发声 |
| 音色区分（#15） | 过零率估频：教练 ~800Hz、河马 ~162Hz（同一段录音） | 两角色可区分 |

**停顿静音断言**（本轮新增，红→绿）：对 10 个停顿窗口（各留 40ms 边界余量）逐窗算 RMS —— 修前最差 0.2514（52 第一逗号 0.2062、58 第三逗号 0.2317），修后**全部 0.0000**。录音测试同时断言 `peak>0.05`（此前 WAV peak=0 也会 Pass）；时间轴新增 DSP 时钟列（`dspAtCapture` + 每帧 `AudioSettings.dspTime`）。

---

## 四、22 项必测场景逐项结果

图例：✅ 自动化验证；⚠️ 部分（参数/计数层面有证据，**未做真人听感录音**）；❌ 未验收。

| # | 必测场景 | 结果 | 证据 / 说明 |
|---:|---|---|---|
| 1 | 同时播放多个普通音效，BGM 不受影响 | ✅ | `AudioManagerTests`（BGM 独立源/独立连续播放）、`AudioClipLoaderTests`（同资源多引用）、`CommonAudioTests` 多次点击、`AudioLoopPlan` 多源调度 |
| 2 | 关闭音乐音量，音效仍然正常 | ✅ | 录音验收期间 `SetBGMVolume(0)` 仍录到对话音效（WAV peak 0.364）；`AudioMixerAssetTests`（BGM/SFX 两分组 + 暴露参数）、`AudioManagerTests.VolumeSettings_PersistInPlayerPrefs_AndReloadOnAwake` |
| 3 | 关闭音效音量，角色声音与按钮音效全部静音 | ✅ | iso 实机录音（短句测试内）：`SetSFXVolume(0)` 后 `PlaySFX(50001)` 期间 **RMS 0.0000**、恢复后 0.15+；**真实 HUD 背包按钮**（`UIAudioButton`→20001）静音点击 **RMS 0.0000**、恢复后 0.0347；`AudioMixerAssetTests`（SFX 组统一控制 UI/交互/战斗/对话） |
| 4 | 同一文件的多个不同片段可以独立播放 | ✅ | iso 实机录音 `PlayModeAudioSegmentLoopRecordingTests`（30003 同一文件内存加 3 条临时条目：0–0.15s 500Hz / 0.45–0.75s 1050Hz / 0.30–0.45s 800Hz 循环）：单播 A f=525、B f=1045；A+B 同播 rms 0.250（单播 0.173）；停 A 后 B 继续 rms 0.176 f=1050；另有片段解析单测 |
| 5 | 循环片段不越界 | ✅ | iso 实机录音（同上测试，C=30003 中段 0.30–0.45s 800Hz loop）：连播 ~1.5s，25 个 50ms 窗 minRms 0.135 / **minF 780–maxF 790**（全程 800Hz，无邻段 500/650/1050 内容、无静音空隙）；Stop 后 rms 0.0000；逐帧 diag（plan.End/timeSamples/AB 源）落盘；接缝听感未人耳确认 |
| 6 | 相同 BGM 切图不从头开始 | ✅ | `PlayFlowProbe`：`SceneBGMController.CurrentBgmId==10001` 且 `CurrentBgmPositionSeconds >= posBefore` |
| 7 | 员工休息室 → 地下拳馆 → 员工休息室 | ✅ | `PlayModeSceneBgmFlowTests` 全链（PlayFlowProbe） |
| 8 | 跨场景地图切换 | ✅ | 同上（跨场景后 `ActiveListeners()==1`、Inner_hospital 静音地图 `CurrentBgmId==0`） |
| 9 | 地下拳馆 → 战斗 → 返回地下拳馆 | ✅ | 同上：`posAfterReturn >= posAtBattle-0.10` 且之后继续前进 |
| 10 | 连续进入两次战斗 | ✅ | 同上：第二次回程 `refsAfterSecond <= refsAfterFirst`、`ActiveListeners()==1` |
| 11 | 打开、关闭背包期间不影响音乐 | ✅ | `PlayFlowProbe`（等 `OpenBagPublic(onReady)` 背包真正可见）：bag visible 期间 bgm 仍 10002、`pos 0.270→0.654`、`ActiveListeners()==1`；`PlayFlowProbe`：`开/关背包不切歌` |
| 12 | 快速连续切换地图，不出现旧音乐延迟覆盖新音乐 | ✅ | 同上：`快速折返后最终稳定在 10002`；`AudioManagerTests.PlayBgm_A_B_A_BackToCurrentCancelsPending_AndBDoseNotOverride` |
| 13 | UI 按钮重复打开后不重复播放 | ✅ | `CommonAudioTests`（RepeatedOpenAndRebind_StillPlaysOncePerClick、ClickThatHidesItself_StillPlaysOnce…） |
| 14 | 交互失败不播放成功音效 | ✅ | `SceneInteractionAudioTests`（Consume_NotEnough_NoSound、GainBuff_InvalidConfig_NoSound、Teleport_InvalidTarget_NoSound、EnterBattle_InvalidBattleConfig_NoSound_NoThrow、FailureWithOverride_StillNoSound 等） |
| 15 | 角色基础音色能够区分 | ✅ | **当前 8a3d792 录音 v2**（`PlayModeCurrentEmotionRecordingTests`，`current_8a3d792_v2/`，每轮独立录音；v1 因缓冲累计作废）：`1003004/52` 教练(50002) 有效发声段过零估频 604Hz(愤怒)/493Hz(普通)、rms≈0.244；`1003004/55` 河马·打字机(50055–50066) **单句 24 次请求 / 11 个不同 id**、50001=0、估频 2414Hz、rms 0.071 → 明显可区分；`PlayModeDialogVoiceTests`（旧 50001/50002）、`CharacterSoundProfileTests` 仍保留。 |
| 16 | 同一角色不同情绪具有可听辨的区别 | ⚠️ | **当前版本（8a3d792，文字驱动）v2 重录** `PlayModeCurrentEmotionRecordingTests`：同一句 1003004/52，愤怒（原表）vs 普通（内存 EmotionOverride=普通）——都 **8 tick**；有效发声 0.473s vs 0.525s（n 22686/25199，只算 |s|>0.005）；rms 0.244 vs 0.243（ratio 1.005，volume 1.2 被钳平）；过零估频 604 vs 493Hz → **freqRatio 1.224**；导出只含该句 WAV `current_8a3d792_v2/cur_1003004_52_angry.wav` / `cur_1003004_52_normal.wav` + timeline，**等用户听感确认**。旧版 ca628d1 证据已作废（旧算法）；v1 录音（`current_8a3d792/`）因缓冲累计作废、保留原样。 |
| 17 | 说话人和旁听者同时改变表情时，仅说话人发声 | ✅ | `PlayModeDialogVoiceTests`（说话人解析按本句 side）、`DialogVoicePlayerTests`（旁白/无音色不响） |
| 18 | 快速跳过、连续对话、关闭窗口没有残留声音 | ✅ | iso 实机录音（短句测试内）：打字中 `TypewriterEffect.Skip()` → 之后 RMS **0.0000**（之前 0.1337）；打字中 `Close<DialogWindow>` → 之后 RMS **0.0000**（之前 0.1305）；另有单测（`DialogVoicePlayerTests.Skipped_DoesNotCatchUp` 等） |
| 19 | 音频配置缺失时游戏业务正常运行 | ✅ | `SceneInteractionAudioTests` 无效配置不响不抛、`CommonAudioTests.Config_...DefaultsToZero`、`AudioCatalogTests.TryGet_MissingId_ReturnsFalse` |
| 20 | 场景切换后只有一个有效 AudioListener | ✅ | `PlayFlowProbe` 多处：`ActiveListeners()==1`（包后/战斗/回程/跨场景/快速折返） |
| 21 | 连续切换后音源池和资源句柄数量不会无限增长 | ✅ | `PlayFlowProbe`：refs 1→1、**resources 3→3**、**voicePool 12→12（active 0→0）**；`AudioClipLoaderTests`（ReleaseToZero/ReleaseOneOfTwoRefs 等） |
| 22 | 编辑器保存后重新打开配置仍然正确 | ✅ | `AudioCatalogIdTests.DeleteRetire_PersistsToAsset_AndReloadStillRetired`、`CharacterSoundProfileTests.DefaultAssets_Exist_…`、`AudioSettingsPanelAssetTests.Prefab_RegisteredAsAddressable` |

**汇总：21 项 ✅，1 项 ⚠️（#16 情绪可听辨 —— 需人耳确认）。**

---

## 五、未完成 / 未验证（如实）

1. **真实混音录音（自动化）已做**：见 §3.3（WAV + 逐帧时间轴）；**人耳听感**与正式素材替换后的实际听感仍未确认。
   - 复跑：iso `-testPlatform PlayMode -testFilter PlayModeDialogRecordingTests`，产物在 `play_iso/recording/`。
2. **素材现状（截至 `8a3d792`，2026-12-29）**：**主仓 `AudioCatalog` 现 86 条** = 12 条基础（10001–10004、20001/20002、30001–30004、50001/50002）+ 主菜单 10 条（20003–20012）+ 对话音效 64 条。**最新角色音色对应关系**：`CharacterSoundProfile_Default` (profileId 0) 路人默认 **50003–50024**（22）；`CharacterSoundProfile` (1) 河马音色·打字机 **50055–50066**（12，`e5513b9` 河马改打字机）；`CharacterSoundProfile_Alien` (3) 外星人 **50025–50054**（30，`1f63bf5` 补进 AudioDialog，之前只加 Catalog 引用没登记 Addressables → 不响）；`CharacterSoundProfile_Coach` (2) 教练 50002；TbPerson：河马 1、教练 2、alien_01/alien_02 3，其余 0 → 落到默认(路人)；`CommonAudioConfig.battle*` 30001–30004；scene bgmId：Staff Lounge/Init 10001、Battle 10003、Doomed Hospital 10004。**仍是临时素材**，正式素材待替换；其它编号 0 → 静音。**录音证据版本区分**：`hippo_voice_1003004_rec.wav`（peak 0.706、50003–50024 请求 74 次、22 id 全覆盖、50001=0、22/22 可加载）是 `e5513b9` **之前**的旧配置（当时 50003–50024 挂在河马 profile1）录的，只能证明「河马 profile → Addressables → 真实对话发声」这条链路；**当前配置**（河马→50055–50066 打字机 12 条，50003–50024 改属路人默认）**已重录**：见 #15/#16 与 `current_8a3d792_v2/`（v2 每轮独立录音；v1 `current_8a3d792/` 因缓冲累计作废，原样保留）。
3. **听感相关**：#3、#16 以及循环接缝、片段截取精度、真实素材下的音色区分，均未做人耳确认。**#16 为唯一挂起项：需用户实际听验 v2 录音**（`current_8a3d792_v2/cur_1003004_52_angry.wav` vs `_normal.wav`）。
4. **键盘物理输入**：批处理无焦点下 `InputAction.WasPressedThisFrame()` 恒 false，键盘实机验收待编辑器里做（`SceneTip`/按钮的键盘确认已在 EditMode 覆盖同一出口）。
4b. **真实 Interactable 三入口（鼠标/键盘/自动触发）与物品/Buff 完整 Play 流程**：自动触发 ✅ `PlayModeInteractableAutoTriggerTests`（OuterCity coach → 1005001、30001 恰好 1 次）。**鼠标入口 ✅**（真实 UGUI：屏幕坐标 + `RaycastAll` 首命中必须就是该按钮 → `ExecuteEvents` 派发，不调 `onClick.Invoke()`）：`PlayModeInteractablePickupTests`（BehindMoon brain：hint 首命中 ButtonText→btn_1；点击→20001=0/30001=0/**30002=1**/30003=0，GetItemCount(1009)+1、OnItemChanged(Added,1009) 1 次、state 0、hint 隐藏、SceneTip 出现→确认按钮首命中 ButtonText→btn_1→20001=1→state=1 且 SaveManager=1→再进入 count 不变）；`PlayModeInteractableBuffTests`（Gym Challenger：hint→30003=1、HasBuff(1)=true、OnBuffChanged 1 次→`Gain_buff/Border/btn_1` 确认→20001=1→收起、HasActiveTip=false→2.4s 无重复结算）；`PlayModeInteractableBuffTimeoutTests`（不点确认：1s 仍显示/HasActiveTip=true/_settled=false/_onSettled 挂起；2.5s 自动收起、HasActiveTip=false、HasBuff 仍 true、四路音效增量全 0；_settled=true、_onSettled=null 结算一次）。**存档隔离（全部 6 个用例统一）**：`PlayModeInteractable` 下的 AutoTrigger/Buff/BuffTimeout/Pickup/Keyboard/Probe 都在开头走 `IsoTestSaveIsolation.Begin(name)`（`SavePathOverride` → scratch `iso_test_saves/<name>.json` + `ClearSave()`）；TearDown **不**恢复 null（GameApp 销毁时会自动保存 → 仍写临时文件），实测 `存档已保存: …/iso_test_saves/probe.json`、iso 正式存档 `…/HippoIsoTest/Hippo Epic ISO/save.json` 修改时间未变。**键盘入口 ✅（Input System 原生注入）**：`PlayModeInteractableKeyboardTests` 临时 `backgroundBehavior=IgnoreFocus`+`editorInputBehaviorInPlayMode=AllDeviceInputAlwaysGoesToGameView`、`AddDevice<Keyboard>`、`QueueStateEvent(new KeyboardState(Key.E))`（退出时移除设备并恢复设置）：第一次 E → `30003=1` HasBuff true、`OnBuffChanged` 1 次、Gain_buff 显示；第二次 E → `20001=1`、30003/30001/30002 全 0、HasActiveTip false、node 收起（确认帧 return 不再触发交互）；再等 3 帧无额外音效。**六条同轮 6/6 通过**。物理键盘手按仍单独标注未做。
5. **正式 Addressables 真资源加载**：仅测试编号/测试音走通，正式资源未验。
6. 71 条历史 EditMode 失败未修（按约定不动）。
7. **PlayMode 全量剩下 6 条历史配置失败**：全量 39 条 **33 通过 / 6 失败**——`PlayModeInventorySimulationTests` 2 条（断言「钱币」实际「牙齿」）、`PlayModeQuestSimulationTests` 4 条（任务表没有 id 1 / 期望 4 实际 0），均为历史测试与配置不一致（gpt 已判定「不是状态污染，单独登记即可」），未改；串跑超时已修（§二 9）。
8. **全量 EditMode 复核**：batchmode 仍被打开的编辑器锁住未跑；改用已打开编辑器的 MCP `run_tests` 跑过一次全量：479 条 **406 通过 / 73 失败**（基线 408/71）。多出的 2 条是编辑器环境差异、与音频改动无关：`ExportPipelineTests.Pipeline_UnknownMode_Fails`（编辑器 PATH=/usr/sbin:/usr/bin:/sbin:/bin 无 python → Win32Exception，与另外 10 条 ExportPipeline 同因）、`UIManagerAsyncRaceTests.CancelThenReopen_SamePanel_OnlyNewRequestOpens`（编辑器里 Scene_Init 带着历史残留 `TestBagPanel`，`FindObjectsOfType<BagPanel>` 数到 2；batchmode 无场景才过）。73 条里**无任何音频相关失败**。

---

## 六、复跑方法

```bash
# 全量 EditMode（主仓）
cd /root/Hippo-s-Epic && ulimit -n 65536 && \
/opt/unity-editor/2022.3.62f3/Editor/Unity -batchmode -nographics -runTests -testPlatform EditMode \
  -testResults <out>.xml -projectPath /root/Hippo-s-Epic -logFile <out>.log

# 单组
-testFilter DialogVoiceAcceptanceTests
-testFilter UIManager
-testFilter AudioSettingsPanelAssetTests

# 隔离副本 PlayMode
cd <play_iso>/Hippo-s-Epic && -testPlatform PlayMode -testFilter PlayModeDialogVoiceTests
```
