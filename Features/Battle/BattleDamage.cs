using System;
using System.Collections.Generic;

namespace DecisiveGambit.Features.Battle {
    /// <summary>只计算用户指定的真实伤害修正，不修改游戏属性或战斗结果。</summary>
    internal static class BattleDamage {
        internal const int Mark = 10006, Berserk = 2000801, GiantGrandGong = 5007002,
            AdaptiveCore = 5007502, SharpeningStone = 5008202, HolySword = 8000001, Culprit = 10671302;
        internal const int Energy = 10014, AirBag = 50086;
        internal const int Precision = 1251201, MaxPrecisionStacks = 3;
        internal const int MinNormalAttackDie = 1, MaxDefenseDie = 6;

        // 只有带破绽的怪物主动挑战摩西时，攻击骰才固定为 0。
        internal static bool IsCriticalFlawChallenge(bool defenderIsMoses, bool attackerIsMonster, bool attackerHasCriticalFlaw) =>
            defenderIsMoses && attackerIsMonster && attackerHasCriticalFlaw;
        internal static int MinimumAttackDie(bool criticalFlawChallenge) => criticalFlawChallenge ? 0 : MinNormalAttackDie;
        internal static bool IsValidAttackDie(int die, int diceLimit, bool criticalFlawChallenge) =>
            diceLimit >= MinNormalAttackDie && (criticalFlawChallenge ? die == 0 : die >= MinNormalAttackDie && die <= diceLimit);

        // 精密技巧由原版同步层数，不能在本地模拟叠层或回合衰减。
        internal static int PrecisionStacks(int progress) => Math.Max(0, Math.Min(MaxPrecisionStacks, progress));
        internal static int PrecisionAttackBonus(int progress) => 2 * PrecisionStacks(progress);
        internal static int PrecisionMinDodgeDie(int progress) => 1 + PrecisionStacks(progress);

        // 原版闪避比较骰点而非攻击总值。最大骰点时原版使用等号；
        // 精密技巧的最低骰点最高为 4，因此最大骰点不会被判为必定闪避。
        internal static bool GuaranteedPrecisionDodge(int progress, int attackDie, int diceLimit, bool criticalFlawChallenge) =>
            PrecisionStacks(progress) > 0 && diceLimit >= PrecisionMinDodgeDie(progress) &&
            IsValidAttackDie(attackDie, diceLimit, criticalFlawChallenge) &&
            attackDie < diceLimit && PrecisionMinDodgeDie(progress) > attackDie;

        // 每个普通 ID 只计算一次，狂暴按独立实例计数。标记可能同时出现在属性和普通 Buff 中。
        internal static int DamageModifier(bool isHero, bool hasPropertyMark, IEnumerable<int> buffIds) {
            bool mark = hasPropertyMark, giantGrandGong = false, core = false, sharpeningStone = false, sword = false, culprit = false;
            int berserk = 0;
            foreach (int id in buffIds) {
                if (id == Mark) mark = true;
                if (!isHero) continue;
                switch (id) {
                    case Berserk: berserk++; break;
                    case GiantGrandGong: giantGrandGong = true; break;
                    case AdaptiveCore: core = true; break;
                    case SharpeningStone: sharpeningStone = true; break;
                    case HolySword: sword = true; break;
                    case Culprit: culprit = true; break;
                }
            }
            return (mark ? 1 : 0) + berserk - (giantGrandGong ? 1 : 0) - (core ? 1 : 0) - (sharpeningStone ? 1 : 0)
                - (sword ? 2 : 0) + (culprit ? 2 : 0);
        }

        // 先保证无额外 Buff 的防御基础伤害至少为 1，再叠加真实伤害修正，最终不小于 0。
        internal static long DefendDamage(long attackTotal, long defenseTotal, int modifier) =>
            Math.Max(0L, Math.Max(1L, attackTotal - defenseTotal) + modifier);
        internal static long DodgeDamage(long attackTotal, bool successful, int modifier) =>
            successful ? 0L : Math.Max(0L, attackTotal + modifier);
        internal static bool LethalEvenWithBestDefense(int hp, long attackTotal, long defensePanelMax, int modifier) =>
            hp > 0 && DefendDamage(attackTotal, defensePanelMax + MaxDefenseDie, modifier) >= hp;

        // 当前增减伤效果不变时，无论攻防面板、出牌加防或骰点怎样，普通防御都无法低于此值。
        internal static long MinimumDefenseDamage(int modifier) => Math.Max(0L, 1L + modifier);
        internal static bool LethalAtDamageFloor(int hp, int modifier) =>
            hp > 0 && MinimumDefenseDamage(modifier) >= hp;

        // 原版已使用战斗牌的实际加成（CardCombatBonus），而非静态配表中的随机范围。
        // 仅在数量完整、加总落在面板范围内且与服务器当前数值相符时收窄范围。
        // 攻击方可能已经把骰点加进 Atk；defense 在选择前还未投骰，故其 die 为 0。
        internal static bool TryExactPanel(int min, int max, int initial, int reported,
            int usedCount, int bonusCount, long bonusSum, int die, out long panel) {
            panel = 0;
            if (min > max || die < 0 || die > MaxDefenseDie) return false;
            if (min == max) { panel = min; return true; }
            if (usedCount < 0 || usedCount != bonusCount) return false;
            long actual = (long)initial + bonusSum;
            if (actual < min || actual > max || (reported != actual && reported != actual + die)) return false;
            panel = actual;
            return true;
        }

        // 准备前保留可用牌带来的生存机会；旧安全气囊规则仍可独立提前准备。
        // 选择阶段已经不能再出牌，按本次实际（或保守范围）攻防值判定，无需安全气囊。
        internal static bool ShouldDodgeForDamage(bool choicePhase, bool unavoidableEnabled, bool afterReadyEnabled,
            bool airBagEnabled, bool hasAirBag, bool noUsableCards,
            int hp, int modifier, bool panelKnown, long attackLower, long defenseUpper) {
            if (hp <= 0) return false;
            if (unavoidableEnabled && LethalAtDamageFloor(hp, modifier)) return true;
            if (!panelKnown || !LethalEvenWithBestDefense(hp, attackLower, defenseUpper, modifier)) return false;
            if (airBagEnabled && hasAirBag) return true;
            return afterReadyEnabled && (choicePhase || noUsableCards);
        }
    }
}
