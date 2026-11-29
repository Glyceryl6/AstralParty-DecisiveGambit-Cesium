# 放手一搏（DecisiveGambit）

**少一点犹豫，多一点决断。**

当战斗已经没有必要继续等待，或者普通防御已无法避免致命伤害时，果断一搏会自动准备或选择闪避。减少不必要的操作，把决定留给真正值得思考的时刻，也让放手一搏更有刺激感。

适配 CesiumLoader SDK 4.1.4。当前版本仅在游戏能够明确识别的合作挑战（PVE）中、本地玩家与怪物交战时自动操作；不处理玩家互斗、PVP、观战、回放、强制教学或未知地图类型。请在允许使用自动操作的模式或房间中使用。

## 功能

| 场景                                              | 自动准备 | 自动闪避 |
|-------------------------------------------------| --- | --- |
| 攻击方或防御方没有可用战斗牌                                  | 是 | 防御方进入选择阶段后另行判断 |
| 防御方拥有「鼠鼠护盾」                                     | 是 | 是 |
| 摩西受到带有「破绽」的怪物挑战                                 | 是 | 是 |
| 摩西拥有「精密技巧」，实际攻击骰点低于最低闪避骰点                       | 保留原有准备规则 | 是 |
| 防御方拥有筹码「安全气囊」、至少 6 层「充能」，且按当前攻防面板即使最高防御仍会受到致命伤害 | 是 | 是，选择阶段重新判断 |
| 普通防御的最低真实伤害已达到当前生命值                             | 是，即使还有防御牌 | 是 |
| 玩家已准备，按实际出牌加成与怪物攻击骰点计算，最高防御仍无法避免致命伤害            | 已准备，无需再次操作 | 是，不要求安全气囊或充能 |

无可用战斗牌并非仅指手牌为空：攻击方需要可用攻击牌，防御方需要可用防御牌，且剩余费用必须足够。零费用的可用战斗牌也算在内。

如果尚有可能救命的防御牌，且未命中上述提前准备规则，Mod 会保留手动出牌的机会。它不会自动打出卡牌、额外投骰或改变战斗结算。

## 伤害判定

### 伤害修正

以下数值表示防御方身上已经生效的 Buff 对受到伤害的修正，并非筹码或角色技能的全部效果。

| Buff / 效果 | 英文名称（已确认或指定） | 受到伤害 | 计算方式 |
| --- | --- | ---: | --- |
| 标记 | Mark | +1 | 玩家和怪物均可拥有；不随层数增加，属性型与普通 Buff 去重 |
| 狂暴 | Berserk | +1 | 玩家每个独立狂暴效果分别计算，不按单个效果的层数计算 |
| 大铜锣 | Giant Grand Gong | -1 | 来自同名筹码；该效果存在时计算一次 |
| 自适应核心 | Adaptive Core | -1 | 来自同名筹码；该效果存在时计算一次 |
| 磨刀石 | Sharpening Stone | -1 | 来自同名筹码；该效果存在时计算一次 |
| 圣剑守护 | — | -2 | 不随层数增加 |
| 真凶 | — | +2 | 不随层数增加 |

除标记外，上表其他修正仅针对玩家。三个减伤筹码的 Buff 可同时生效并分别计算；仅拥有筹码而未获得对应 Buff，不会被当作已经生效的减伤。鼠鼠护盾和安全气囊单独作为决策条件处理，不计入这张常规伤害修正表。

### 普通防御与闪避

- **最终攻击值**：攻击面板（含已生效的攻牌及面板加成）+ 实际攻击骰点，已经包含的加成不重复计算。
- **最终防御值**：防御面板 + 防御骰点 + 尚未包含在面板中的防御加成。当前实现优先读取已用防御牌的实际加成；不另行推算未知的特殊防御 Buff。
- **普通防御**：基础伤害至少为 1，再叠加上表的伤害修正，最终伤害不小于 0。
- **闪避**：成功时不受伤害；失败时不计防御值，承受全额攻击伤害及对应修正（最低为 0）。鼠鼠护盾、安全气囊等特殊结算仍由原版处理。

设最终攻击为 `A`、最终防御为 `F`、已知伤害修正合计为 `M`：

```text
普通防御伤害 = max(0, max(1, A - F) + M)
普通防御最低真实伤害 = max(0, 1 + M)
闪避成功伤害 = 0
闪避失败伤害 = max(0, A + M)
```

### 什么时候会放手一搏？

| 当前生命值 | 防御方状态 | 普通防御最低真实伤害 | 决策 |
| ---: | --- | ---: | --- |
| 1 | 无增减伤 | 1 | 即使还有加防牌也自动准备、闪避 |
| 2 | 标记 | 2 | 自动准备、闪避 |
| 3 | 两个独立狂暴 | 3 | 自动准备、闪避 |
| 2 | 标记 + 大铜锣 | 1 | 单凭最低伤害不能判定必死 |
| 1 | 圣剑守护 | 0 | 单凭最低伤害不能判定必死 |

当最低伤害不足以致死时，还会判断实际攻击与最高防御是否足以保命。准备阶段普通攻击骰点下限为 1；只有带有破绽的怪物挑战摩西时才以 0 计算。选择阶段读取实际攻击骰点，并检查是否符合对应范围；异常或尚未同步的数值不用于骰点相关决策。最高防御骰点按 6 计算。

例如：怪物最终攻击为 13，玩家当前生命为 3，初始防御为 3，打出的防御牌实际增加 1 点防御（不是牌面最大加成 5）。即使防御骰掷出 6，最终防御也只有 10，至少受到 3 点伤害。此时 Mod 会在准备完成后的选择阶段自动闪避，无需安全气囊。

若防御牌实际加成还未同步，Mod 会采用原版防御上限；攻击数据不完整时取可靠下界，无法取得必要数据时保留手动操作。它不会重复计算攻击骰或已纳入面板的牌值。

### 判定边界

上述「必死」指当前已知攻防和伤害修正下的普通防御致死预测，而非保证角色最终死亡。未出牌的治疗、改变生命值或伤害修正的特殊效果，以及服务器额外结算规则，未纳入完整模拟。Mod 不保证闪避成功，也不替代原版的技能、筹码、骰点或伤害结算。

同一原版操作序号最多自动提交一次，规则稳定 150 毫秒后调用原版按钮。数据未就绪、按钮锁定、正在拖牌、操作已提交或防御选择阶段禁止闪避时，保留手动操作。

## 配置

首次启动后，CesiumLoader 在 `AstralParty_ModLoader/mods/DecisiveGambit/config.json` 中注册默认配置：

```json
{
  "decision.enabled": true,
  "decision.autoReadyNoCard": true,
  "decision.dodgeWithShield": true,
  "decision.dodgeAgainstCriticalFlaw": true,
  "decision.dodgeWithAirBag": true,
  "decision.dodgeUnavoidableDamage": true,
  "decision.dodgeLethalAfterReady": true,
  "decision.dodgeWithPrecision": true,
  "decision.logActions": true
}
```

| 配置键 | 用途 |
| --- | --- |
| `decision.enabled` | 启用果断一搏 |
| `decision.autoReadyNoCard` | 无可用战斗牌时自动准备 |
| `decision.dodgeWithShield` | 拥有鼠鼠护盾时自动准备、闪避 |
| `decision.dodgeAgainstCriticalFlaw` | 摩西受到带有破绽的怪物挑战时自动准备、闪避 |
| `decision.dodgeWithAirBag` | 安全气囊已激活且充能至少 6 层，最高防御仍致死时自动准备、闪避 |
| `decision.dodgeUnavoidableDamage` | 最低真实伤害已致死时自动准备、闪避 |
| `decision.dodgeLethalAfterReady` | 准备后最高防御仍致死时自动闪避（也用于无剩余可用牌时的提前致死判断） |
| `decision.dodgeWithPrecision` | 摩西拥有精密技巧且实际攻击骰点低于最小闪避骰点时自动闪避 |
| `decision.logActions` | 记录每次自动操作的原因与伤害依据 |

全部选项默认为 `true`，可独立关闭。升级时，Mod 会用以下旧键的值初始化缺失的新键（包括 `false`）；新旧键同时存在时以新键为准。旧键保留供回退，确认新键已经写入后可以手动删除旧键及相应旧说明，不影响其他配置。

| 旧键 | 新键 |
| --- | --- |
| `decision.dodgeBuff1071101` | `decision.dodgeWithShield` |
| `decision.dodgeHero125` | `decision.dodgeAgainstCriticalFlaw` |
| `decision.dodgeLethalWithEnergyRelic` | `decision.dodgeWithAirBag` |

旧版 `AstralPartyPveCombatDecision` 或 `BattleDecision` 的 `config.json` 可在退出游戏后复制到新目录，缺失项会自动补齐。请先备份并将旧 Mod 目录移出 `mods/`，避免重复执行自动操作。

## 编译与安装

1. 准备与当前游戏匹配的引用程序集及 CesiumLoader.SDK 4.1.4，放入 `refs/`（具体引用见 `DecisiveGambit.csproj`）。
2. 在项目根目录执行 `dotnet build DecisiveGambit.csproj -c Release`。
3. 将生成的 `DecisiveGambit.dll` 和 `DecisiveGambit.json` 部署到 `AstralParty_ModLoader/mods/DecisiveGambit/`。无其他 Mod 依赖。

本 Mod 声明 `GameActions` 能力，实际调用原版战斗操作按钮；请遵守游戏及房间对自动操作的规定。

## 参考

- [CesiumLoader SDK 4.1.4](https://github.com/higashitaniyume/CesiumLoader/releases/tag/modloader-4.1.4)
- [游戏官方公告（中文）](https://steamcommunity.com/app/2622000/allnews/?l=tchinese) 与 [英文公告](https://steamcommunity.com/app/2622000/allnews/?l=english)：用于核对安全气囊、磨刀石等筹码名称与效果；完整技能说明以上述游戏术语及实际游戏版本为准。
