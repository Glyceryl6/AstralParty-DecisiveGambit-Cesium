# 果断一搏（DecisiveGambit）

少一点犹豫，多一点决断。在没有可用战斗牌、满足特殊闪避条件，或普通防御已经无法避免死亡时，自动准备或选择闪避，让战斗节奏更紧凑，也保留放手一搏的刺激感。适用于 CesiumLoader SDK 4.1.4。

当前实现沿用原有运行条件：只在明确的 PVE 地图、本地玩家与怪物之间的战斗中执行原版 FightWindow 操作；PVP、玩家互斗、未知地图类型、观战、回放及强制教学均不自动操作。Mod 声明 GameActions 能力；请在允许自动操作的模式或房间使用。

## 功能

- 攻防双方无对应类型、费用可支付的战斗牌时自动准备（只操作本地玩家）。
- 防御方拥有 Buff 1071101，或角色 ID 125 且攻击怪物拥有 Buff 1250201 时，自动准备并在选择阶段闪避。
- 若普通防御的最低真实伤害已不小于当前 HP，自动准备并闪避，即使手上有防御牌也不浪费纯加防牌。例如 1 HP 无增减伤、3 HP 且两个独立狂暴。能改变生命值、增减伤效果的其他特殊牌未纳入这一判断。
- 保留能量（10014）至少 6、激活筹码 50086 且当前面板下最高防御仍必死时的自动准备和闪避规则。
- 玩家手动出防御牌、手动准备或 Mod 自动准备后，等待原版怪物攻击骰点及闪避选择阶段；若实际攻防面板与最大防御骰点仍无法存活，自动闪避，不要求能量或筹码。
- 准备阶段如果最低伤害尚不足以致死、也没有命中旧特殊规则，但还有可能救命的可用防御牌，保留手动出牌机会。不自动使用卡牌、不额外投骰。

## 伤害判定

普通防御 `max(0, max(1, 最终攻击 - 最终防御) + M)`。其中 M 为伤害修正：标记 10006 +1（属性型和普通 Buff 去重）；狂暴 2000801 每个独立实例 +1；大铜锣 5007002、自适应核心 5007502、磨刀石 5008202 各 -1；圣剑守护 8000001 -2；真凶 10671302 +2。除狂暴外同 ID 只计算一次；除标记外只计算玩家效果。闪避成功 0，失败 `max(0, 最终攻击 + M)`。

最低真实伤害 `max(0, 1 + M)`，与防御面板无关。准备时攻击骰点保守下限 0；选择阶段读取已显示的实际攻击骰点。最高防御为当前防御面板（包含已打出的牌）+6。原版 `BattleRole.CardCombatBonus` 记录已经使用的卡的实际加成；数量完整、与 `InitDef/Def`、`InitAtk/Atk` 及原版面板范围相符时使用实际值，否则攻击取 MinAtk、防御取 MaxDef。不会重复加牌值或攻击骰点。选择阶段不再假设玩家能继续打牌。只判断给定 Buff 和当前已知数据，不推算未知特殊效果、未出牌效果及服务器未公开规则。

每个原版操作序号最多提交一次；规则稳定 150ms 后调用原版按钮。数据未就绪、按钮锁定、正在拖牌、已提交、禁止闪避时保留手动操作。闪避不保证成功，也不会改变骰点或服务器结算。

## 配置

`AstralParty_ModLoader/mods/DecisiveGambit/config.json` 首次自动注册：

```json
{
  "decision.enabled": true,
  "decision.autoReadyNoCard": true,
  "decision.dodgeBuff1071101": true,
  "decision.dodgeHero125": true,
  "decision.dodgeLethalWithEnergyRelic": true,
  "decision.dodgeUnavoidableDamage": true,
  "decision.dodgeLethalAfterReady": true,
  "decision.logActions": true
}
```

旧版配置键仍兼容；退出游戏后，将原 `AstralPartyPveCombatDecision/config.json`（或更早的 `BattleDecision/config.json`）复制到新目录，缺失配置会自动补齐。请先备份并将两个旧版 Mod 目录移出 `mods/`，避免重复执行战斗操作。不要覆盖其他 Mod 的文件。

## 编译及测试

将当前游戏匹配的引用程序集及 CesiumLoader.SDK 4.1.4 放入 `refs/`，详见 `DecisiveGambit.csproj`。执行 `dotnet build DecisiveGambit.csproj -c Release`；部署生成的同名 DLL 和 JSON。无其他 Mod 依赖。

纯伤害及规则测试（不依赖游戏 DLL，需要 .NET 8 SDK）：`dotnet run --project Tests/BattleDamageChecks.csproj`。

SDK：https://github.com/higashitaniyume/CesiumLoader/releases/tag/modloader-4.1.4
