using System;
using System.Collections.Generic;
using System.Reflection;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Mods;
using Core;
using Core.Scene;
using FairyGUI;
using GameLogic;
using party.model;
using UI;

namespace DecisiveGambit.Features.Battle {
    /// <summary>只观察本地有效操作，通过原版按钮执行。不直接调用 RPC，不修改骰点、Buff 或属性。</summary>
    internal sealed class DecisiveGambitService {
        private readonly ModBase _owner;
        private bool _configured, _unavailableLogged;
        private string? _lastError;
        private long _roomId;
        private RoomInfo? _room;
        private readonly HashSet<long> _submitted = new HashSet<long>();
        private long _candidateSn;
        private int _candidateStep;
        private string? _candidateReason;
        private DateTime _candidateSince;
        private const int UseCardsStep = 3, ChooseStep = 5;
        private const int Shield = 1071101, MosesHeroId = 125, CriticalFlaw = 1250201;
        // FightWindow 私有操作序号是原版按钮的前置条件。只读取，不写入；若版本不匹配则保持手动。
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
        private FieldInfo? CardSn, DodgeSn, NoDodge, EventBridgeField, EventLockField;
        private bool _fieldsChecked;
        private bool CheckFields() {
            if (!_fieldsChecked) {
                _fieldsChecked = true;
                CardSn = typeof(FightWindow).GetField("useBattleCardSn", InstanceFields);
                DodgeSn = typeof(FightWindow).GetField("dodgeChoice", InstanceFields);
                NoDodge = typeof(FightWindow).GetField("dodgeNoAvailable", InstanceFields);
                EventBridgeField = typeof(EventListener).GetField("_bridge", InstanceFields);
                EventLockField = typeof(EventBridge).GetField("_isLocking", InstanceFields);
            }
            return CardSn != null && DodgeSn != null && NoDodge != null && EventBridgeField != null && EventLockField != null;
        }

        internal DecisiveGambitService(ModBase owner) { _owner = owner; }
        private bool Enabled(string key, bool fallback = true) => _owner.Config?.GetBool(key, fallback) ?? fallback;
        private void InitConfig() {
            if (_configured || _owner.Config == null) return;
            _owner.Config.SetDefault("decision.enabled", true, ConfigDoc.All("启用果断一搏；在符合规则时自动准备或闪避，减少犹豫与等待"));
            _owner.Config.SetDefault("decision.autoReadyNoCard", true, ConfigDoc.All("无可用战斗牌时自动准备"));
            // 新键优先；缺失时继承旧键（包括 false）。保留旧项供回退，不再注册旧项。
            _owner.Config.SetDefault("decision.dodgeWithShield", Enabled("decision.dodgeBuff1071101"), ConfigDoc.All("防御方拥有鼠鼠护盾（Shield）时自动准备及闪避"));
            _owner.Config.SetDefault("decision.dodgeAgainstCriticalFlaw", Enabled("decision.dodgeHero125"), ConfigDoc.All("摩西受到带有破绽（Critical Flaw）的怪物挑战时自动准备及闪避"));
            _owner.Config.SetDefault("decision.dodgeWithAirBag", Enabled("decision.dodgeLethalWithEnergyRelic"), ConfigDoc.All("充能至少 6 层、已激活安全气囊（Air Bag），按当前面板防御仍致死时自动准备及闪避"));
            _owner.Config.SetDefault("decision.dodgeUnavoidableDamage", true, ConfigDoc.All("最低真实伤害已致死时即使有牌也准备并闪避（含1血无增减伤）"));
            _owner.Config.SetDefault("decision.dodgeLethalAfterReady", true, ConfigDoc.All("无需充能或安全气囊；准备后按实际出牌加成和攻击骰点，若最高防御仍致死则闪避"));
            _owner.Config.SetDefault("decision.dodgeWithPrecision", true, ConfigDoc.All("摩西拥有精密技巧，实际攻击骰点低于最小闪避骰点时自动闪避"));
            _owner.Config.SetDefault("decision.logActions", true, ConfigDoc.All("每次自动操作记录规则与伤害依据"));
            _owner.Config.SaveIfDirty(); _configured = true;
        }

        internal void Clear() {
            _room = null; _roomId = 0; _submitted.Clear(); ResetCandidate(); _lastError = null;
        }
        private void ResetCandidate() { _candidateSn = 0; _candidateStep = 0; _candidateReason = null; }

        internal void Tick() {
            try { InitConfig(); TickCore(); }
            catch (Exception ex) {
                ResetCandidate();
                string error = ex.GetType().Name + ": " + ex.Message;
                if (error != _lastError) { _lastError = error; SdkLog.Warn("DecisiveGambit", "战斗数据暂不可用，保留手动操作：" + error); }
            }
        }

        private void TickCore() {
            if (!Enabled("decision.enabled")) { ResetCandidate(); return; }
            if (!GameLogicManager.hasInstance || !UIManager.hasInstance || !Core.Scene.SceneManager.hasInstance ||
                Core.Scene.SceneManager.inst.currentType.Value != SceneType.Battle) { Clear(); return; }
            GameLogicManager game = GameLogicManager.inst;
            RoomInfo? room = game.room?.curRoomInfo;
            // 排除回放、观战及强制教学；不创建伪造操作、不接管游戏的教程引导。
            if (room == null || !game.room.IsInRoom || game.room.roomController.roomStateType != RoomStateType.RUNNING) { Clear(); return; }
            if (!ReferenceEquals(room, _room) || room.Id != _roomId) { Clear(); _room = room; _roomId = room.Id; }
            if (room.MapType == 2 || room.MapType == 10 || game.replay?.Session?.IsReplay == true) { ResetCandidate(); return; }
            // BattleConfig.IsPVE 对缺失配表默认返回 true；必须先检查真实配表，未知模式不自动操作。
            var mapMode = room.MapType.GetGameModeInfoConfigure();
            if (mapMode == null || mapMode.MapModeGroup != 1 || !room.IsPVE()) { ResetCandidate(); return; }
            long selfId = game.account.GetPlayerID();
            if (selfId == 0L || game.watch?.IsWatcher(selfId) == true) { ResetCandidate(); return; }
            var fight = game.fight?.battleFightData;
            if (fight == null || fight.isEnd || fight.attackerInfo == null || fight.defenderInfo == null) { ResetCandidate(); return; }
            BattleRole attack = fight.attackerInfo, defense = fight.defenderInfo;
            bool isDefense = defense.PlayerId == selfId;
            if (!isDefense && attack.PlayerId != selfId) { ResetCandidate(); return; }
            BattlePlayerData? self = game.battle.GetPlayerDataById(selfId);
            BattlePlayerData? opponent = game.battle.GetPlayerDataById(isDefense ? attack.PlayerId : defense.PlayerId);
            if (self == null || self.player == null || self.player.Id != selfId || self.characterType != CharacterType.Hero ||
                self.Property == null || self.Property.HP.Value <= 0 || self.buffContainer?._buffDict == null || opponent == null || opponent.characterType != CharacterType.Monster) { ResetCandidate(); return; }
            FightWindow window = UIManager.inst.Fight;
            if (window == null || window.isDisposed || !window.isShowing || !(window.contentPane is UIFightWindow ui) ||
                !ui.onStage || ui.playerState.selectedIndex != (isDefense ? 1 : 0) || GObject.draggingObject != null) { ResetCandidate(); return; }
            int step = ui.step.selectedIndex;
            if (step != UseCardsStep && step != ChooseStep || step == ChooseStep && !isDefense) { ResetCandidate(); return; }
            if (!CheckFields()) {
                if (!_unavailableLogged) { _unavailableLogged = true; SdkLog.Warn("DecisiveGambit", "原版操作字段不匹配，自动操作已停用，请检查游戏版本。"); }
                ResetCandidate(); return;
            }
            long sn = (long)((step == UseCardsStep ? CardSn! : DodgeSn!).GetValue(window) ?? 0L);
            if (sn == 0 || _submitted.Contains(sn) || room._finishSn.Contains(sn)) { ResetCandidate(); return; }
            GButton button = step == UseCardsStep ? ui.com_Card.btn_FinishPkCard : ui.btn_Dodge;
            if (!ButtonReady(button) || step == ChooseStep && ((bool)(NoDodge!.GetValue(window) ?? true) || ui.btn_Dodge.available.selectedIndex != 0)) { ResetCandidate(); return; }
            if (step == UseCardsStep && fight.isFinishCard != null && fight.isFinishCard.TryGetValue(selfId, out bool finished) && finished) { ResetCandidate(); return; }

            bool choicePhase = step == ChooseStep;
            // 必死最低伤害和特殊 Buff 规则不依赖手牌数据，优先判断；只在需要时检查剩余手牌。
            string? reason = isDefense ? DodgeReason(self, opponent, attack, defense, choicePhase, false) : null;
            if (reason == null && !choicePhase && Enabled("decision.autoReadyNoCard") &&
                NoUsableCards(game, self, isDefense ? defense : attack, isDefense)) {
                reason = (isDefense ? DodgeReason(self, opponent, attack, defense, false, true) : null) ?? "无可用战斗牌";
            }
            if (reason == null) { ResetCandidate(); return; }
            // 等两个以上的更新机会，给原版状态与手牌刷新时间；若规则或操作变化则重新判断。
            DateTime now = DateTime.UtcNow;
            if (_candidateSn != sn || _candidateStep != step || _candidateReason != reason) {
                _candidateSn = sn; _candidateStep = step; _candidateReason = reason; _candidateSince = now; return;
            }
            if ((now - _candidateSince).TotalMilliseconds < 150d) return;
            _submitted.Add(sn); ResetCandidate();
            // 原版 EventListener 会遵循 Retain/Release；不强制释放，也不绕过原版的合法性检查。
            button.onClick.Call();
            if (Enabled("decision.logActions")) {
                int stacks = self.player.Hero.HeroId == MosesHeroId ? ReadPrecisionStacks(self) : 0;
                // 攻击面板是原版同步结果，只记录精密技巧的理论贡献，不再次叠加。
                string precision = stacks > 0 && !isDefense
                    ? $"；精密技巧={stacks}层（攻击+{BattleDamage.PrecisionAttackBonus(stacks)}，不重复加算）；原版攻击面板={attack.MinAtk}~{attack.MaxAtk}"
                    : "";
                SdkLog.Info("DecisiveGambit", $"自动{(step == UseCardsStep ? "准备" : "闪避")}：{reason}；战斗={fight.battleId}；操作={sn}{precision}");
            }
        }

        private bool ButtonReady(GButton button) {
            if (button == null || button.isDisposed || !button.onStage || !button.visible || !button.touchable || button.grayed ||
                button.onClick.isEmpty || button.onClick.isDispatching) return false;
            object? bridge = EventBridgeField?.GetValue(button.onClick);
            return bridge != null && EventLockField?.GetValue(bridge) is bool locked && !locked;
        }

        private static bool NoUsableCards(GameLogicManager game, BattlePlayerData self, BattleRole role, bool isDefense) {
            var container = self.cardContainer;
            var cards = container?._HandCards;
            if (cards == null || container == null || cards.Count != container.CardCount || role.Cost < 0 || game.card?.cardActions == null) return false;
            EffectType needed = isDefense ? EffectType.Defense : EffectType.Attack;
            foreach (HandCardData card in cards) {
                if (card == null || card.Config == null) return false; // 未知数据不能当成没有牌。
                if (role.UseCards.Contains(card.Guid)) continue;
                if (card.Config.EffectType != needed) continue;
                // 原版 FightWindow.GetCost 调用同一 Card.GetCostValue；配表缺失时保持手动。
                if (!game.card.cardActions.TryGetValue(card.CardId, out var action) || action == null) return false;
                int cost = action.GetCostValue(self.player.Id, card);
                if (cost <= role.Cost) return false;
            }
            return true;
        }

        private string? DodgeReason(BattlePlayerData self, BattlePlayerData attacker, BattleRole attack, BattleRole defense,
            bool choicePhase, bool noUsableCards) {
            if (Enabled("decision.dodgeWithShield", Enabled("decision.dodgeBuff1071101")) && HasBuff(self, Shield)) return "防御方拥有鼠鼠护盾（Shield）";
            // 破绽的零骰点是战斗条件，不受自动闪避配置开关影响。
            bool criticalFlawChallenge = BattleDamage.IsCriticalFlawChallenge(self.player.Hero.HeroId == MosesHeroId,
                attacker.characterType == CharacterType.Monster, HasBuff(attacker, CriticalFlaw));
            if (Enabled("decision.dodgeAgainstCriticalFlaw", Enabled("decision.dodgeHero125")) && criticalFlawChallenge)
                return "摩西受到带有破绽（Critical Flaw）的怪物挑战";

            // 只有实际攻击骰点已确定且原版允许闪避时，才启用新的精密技巧规则。
            // 不因为当前层数较高就提前放弃仍可能有用的防御牌。
            if (choicePhase && Enabled("decision.dodgeWithPrecision") && self.player.Hero.HeroId == MosesHeroId) {
                int stacks = ReadPrecisionStacks(self);
                if (stacks > 0 && TryReadAttackDie(attack, criticalFlawChallenge, out int attackDie) &&
                    BattleDamage.GuaranteedPrecisionDodge(stacks, attackDie, StaticGlobalData.GAME_JUDGE_DICE_LIMIT, criticalFlawChallenge))
                    return $"精密技巧确保闪避成功；层数={stacks}；攻击加成=+{BattleDamage.PrecisionAttackBonus(stacks)}（原版面板已处理）；" +
                        $"最小闪避骰点={BattleDamage.PrecisionMinDodgeDie(stacks)}；怪物攻击骰={attackDie}";
            }

            int hp = self.Property.HP.Value;
            int modifier = DamageModifier(self);
            bool floorEnabled = Enabled("decision.dodgeUnavoidableDamage");
            if (floorEnabled && BattleDamage.LethalAtDamageFloor(hp, modifier))
                return $"最低真实伤害已致死（不受防御骰点及加防牌影响）；最低伤害={BattleDamage.MinimumDefenseDamage(modifier)}；伤害修正={modifier}；HP={hp}";

            bool airBagEnabled = Enabled("decision.dodgeWithAirBag", Enabled("decision.dodgeLethalWithEnergyRelic"));
            bool afterReadyEnabled = Enabled("decision.dodgeLethalAfterReady");
            bool hasChargedAirBag = airBagEnabled && EnergyCount(self) >= 6 && self.player.SelectedRelics != null &&
                self.player.SelectedRelics.TryGetValue(BattleDamage.AirBag, out bool active) && active;
            if (!hasChargedAirBag && !(afterReadyEnabled && (choicePhase || noUsableCards))) return null;
            if (attack.MinAtk < 0 || attack.MaxAtk < attack.MinAtk || defense.MaxDef < 0 || defense.MinDef > defense.MaxDef) return null;

            // PVE 怪物在玩家准备后自动掷骰。准备时只取可能的最低点数；选择时使用原版实际点数。
            int die = BattleDamage.MinimumAttackDie(criticalFlawChallenge);
            if (choicePhase && !TryReadAttackDie(attack, criticalFlawChallenge, out die)) return null;
            // 准备阶段的下限是预测值，不是已包含于面板的实掷骰点。
            bool attackExact = TryReadPanel(attack, true, choicePhase ? die : 0, out long attackPanel);
            bool defenseExact = TryReadPanel(defense, false, 0, out long defensePanel);
            // 攻击取下界，防御取上界；已知实际牌值时缩小范围，不能再把牌值加一次。
            long attackLower = (attackExact ? attackPanel : attack.MinAtk) + die;
            long defenseUpper = defenseExact ? defensePanel : defense.MaxDef;
            if (!BattleDamage.ShouldDodgeForDamage(choicePhase, floorEnabled, afterReadyEnabled, airBagEnabled,
                hasChargedAirBag, noUsableCards, hp, modifier, true, attackLower, defenseUpper)) return null;
            long bestDefense = defenseUpper + BattleDamage.MaxDefenseDie;
            long damage = BattleDamage.DefendDamage(attackLower, bestDefense, modifier);
            long dodgeFailDamage = BattleDamage.DodgeDamage(attackLower, false, modifier);
            string reason = hasChargedAirBag ? "充能≥6且安全气囊已激活，最高防御仍致死" :
                choicePhase ? "准备后最高防御仍致死" : "无剩余可用防御牌，最高防御仍致死";
            return $"{reason}；攻击面板={(attackExact ? "实际" : "下界")}={attackLower - die}；攻击骰={die}；攻击下限={attackLower}；" +
                $"防御面板={(defenseExact ? "实际" : "上界")}={defenseUpper}；最大防御={bestDefense}；" +
                $"伤害修正={modifier}；最低伤害={damage}；闪避失败伤害下限={dodgeFailDamage}；HP={hp}；已用防御牌={defense.UseCards.Count}";
        }

        private static bool TryReadPanel(BattleRole role, bool isAttack, int die, out long panel) {
            int used = role.UseCards.Count;
            var bonuses = role.CardCombatBonus;
            long sum = 0;
            int count = 0;
            foreach (var bonus in bonuses) {
                if (bonus == null) continue;
                sum += bonus.CardBonus;
                count++;
            }
            return BattleDamage.TryExactPanel(isAttack ? role.MinAtk : role.MinDef, isAttack ? role.MaxAtk : role.MaxDef,
                isAttack ? role.InitAtk : role.InitDef, isAttack ? role.Atk : role.Def,
                used, count, sum, die, out panel);
        }

        private static bool TryReadAttackDie(BattleRole attack, bool criticalFlawChallenge, out int die) {
            die = 0;
            var director = BattleSceneController.inst?.directorManager;
            if (director == null || director.attackerId != attack.PlayerId) return false;
            var info = director.attacker?._UI?.com_Attack;
            // state 1 是骰点；state 2 已变为结算总值。不要误用总值或上一场骰点。
            if (info == null || info.showPoint.selectedIndex != 1) return false;
            return int.TryParse(info.com_Point.txt_Point.text, out die) &&
                BattleDamage.IsValidAttackDie(die, StaticGlobalData.GAME_JUDGE_DICE_LIMIT, criticalFlawChallenge);
        }

        private static bool HasBuff(BattlePlayerData player, int id) {
            var buffs = player.buffContainer?._buffDict;
            if (buffs == null) return false;
            foreach (var entry in buffs) if (entry.Value != null && entry.Value.BuffId == id) return true;
            return false;
        }
        private static int ReadPrecisionStacks(BattlePlayerData self) {
            int count = 0;
            var buffs = self.buffContainer?._buffDict;
            if (buffs == null) return 0;
            foreach (var entry in buffs)
                if (entry.Value != null && entry.Value.BuffId == BattleDamage.Precision)
                    count = Math.Max(count, entry.Value.Progress);
            return BattleDamage.PrecisionStacks(count);
        }
        private static int EnergyCount(BattlePlayerData self) {
            int count = self.Property.EnergyNum?.property?.Value ?? 0;
            foreach (var entry in self.buffContainer._buffDict)
                if (entry.Value != null && entry.Value.BuffId == BattleDamage.Energy) count = Math.Max(count, entry.Value.Progress);
            return count;
        }
        private static int DamageModifier(BattlePlayerData self) {
            var ids = new List<int>();
            foreach (var entry in self.buffContainer._buffDict) if (entry.Value != null) ids.Add(entry.Value.BuffId);
            return BattleDamage.DamageModifier(self.characterType == CharacterType.Hero,
                (self.Property.MarkCount?.property?.Value ?? 0) > 0, ids);
        }
    }
}
