using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public sealed class BattleTimelinePlaybackContext
{
    public MonoBehaviour CoroutineHost;
    public Kard PlayerCard;
    public Kard EnemyCard;
    public string PlayerCardId;
    public string EnemyCardId;
    public Attack AttackComponent;
    public MultiplayerCardAnimator CardAnimator;
    public HealthBar PlayerLifeBar;
    public HealthBar EnemyLifeBar;
    public TMP_Text DialogText;
    public GameObject PlayerBoard;
    public GameObject EnemyBoard;
    public bool ResetCardsAfterPlayback;
    public string CompletionDialog;
    public float DialogDelaySeconds = 1.5f;
    public float TickDelaySeconds = 0.3f;
    public float InterAttackDelaySeconds = 0.5f;
    public float FinalDelaySeconds = 1f;
}

public static class BattleTimelinePlayback
{
    private const int CarHitAttackId = 7;
    private const int ExperimentAttackId = 41;

    public static IEnumerator Play(BattleTimelinePlaybackContext context, List<BattleStep> steps)
    {
        if (context == null || steps == null)
        {
            yield break;
        }

        int executedAttacks = 0;
        int selfDamagePlayedWithAttackIndex = -1;

        for (int i = 0; i < steps.Count; i++)
        {
            BattleStep step = steps[i];
            if (step == null)
            {
                continue;
            }

            Kard actor = GetCardById(context, step.ActorCardId);
            Kard target = GetCardById(context, step.TargetCardId);
            bool isPlayerActor = actor != null && actor.cardId == context.PlayerCardId;

            switch (step.Type)
            {
                case BattleStepType.Attack:
                    if (actor == null || target == null || step.Skipped || step.Blocked)
                    {
                        break;
                    }

                    if (actor.health <= 0 || target.health <= 0)
                    {
                        break;
                    }

                    if (executedAttacks > 0)
                    {
                        yield return new WaitForSeconds(context.InterAttackDelaySeconds);
                    }

                    if (string.Equals(step.Source, "confusion", StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.LogWarning($"[CONFUSION] Random attack playback: card={actor.cardId}, attackId={step.AttackId}");
                    }

                    int attackerSelfDamage = 0;
                    if (step.AttackId == CarHitAttackId || step.AttackId == ExperimentAttackId)
                    {
                        selfDamagePlayedWithAttackIndex = FindAttackSelfDamageStep(steps, i, step.ActorCardId);
                        if (selfDamagePlayedWithAttackIndex >= 0)
                        {
                            attackerSelfDamage = steps[selfDamagePlayedWithAttackIndex].Amount;
                        }
                    }

                    yield return ExecuteAttackAnimation(
                        context,
                        actor,
                        target,
                        step.AttackId,
                        GetAttackDamageFromTimeline(steps, i, step.ActorCardId, step.TargetCardId),
                        GetAttackHealFromTimeline(steps, i, step.ActorCardId),
                        isPlayerActor,
                        attackerSelfDamage,
                        step.EffectsApplied,
                        step.AttackResult,
                        step.AttackerEffectsApplied
                    );
                    executedAttacks++;
                    break;

                case BattleStepType.StatChange:
                    if (target != null && !string.IsNullOrEmpty(step.StatName) && step.Amount != 0)
                    {
                        yield return BattleStatPlayback.PlayTimelineStatChange(
                            target,
                            step.Amount,
                            step.StatName,
                            context.CardAnimator
                        );
                    }
                    break;

                case BattleStepType.Blocked:
                    if (actor != null)
                    {
                        yield return PlayBlockAnimation(context, actor, step.BlockedBy);
                    }
                    break;

                case BattleStepType.SelfDamage:
                    if (i != selfDamagePlayedWithAttackIndex && actor != null && step.Amount > 0)
                    {
                        yield return PlaySelfDamageAnimation(context, actor, step.Amount, isPlayerActor);
                    }
                    break;

                case BattleStepType.EffectTriggered:
                    if (actor != null)
                    {
                        yield return PlayEffectTriggeredAnimation(context, actor, step.EffectType);
                    }
                    break;

                case BattleStepType.EffectApplied:
                    if (target != null)
                    {
                        Color applicationColor = GetDialogColor(context, step.ActorCardId);
                        yield return AttackRegistry.PlayEffectApplication(
                            step.AttackId, target, step.EffectType,
                            context.AttackComponent != null ? context.AttackComponent.attackAnimations : null,
                            message => ShowDialog(context, message, applicationColor));
                        var effectData = new Dictionary<string, object>
                        {
                            { "type", step.EffectType },
                            { "duration", step.Duration },
                            { "source", step.Source },
                        };
                        yield return BattleEffectPlayback.AddEffectIconOnly(
                            target,
                            effectData,
                            target.cardId == context.PlayerCardId
                        );
                    }
                    break;

                case BattleStepType.EffectRemoved:
                    if (target != null)
                    {
                        yield return RemoveEndedEffectIcon(context, target, step.EffectType);
                        if (step.EffectType == 4 && step.RemovalReason == "recovered")
                        {
                            yield return ShowDialog(context, $"{target.cardName}'s irradiation is gone",
                                GetDialogColor(context, step.ActorCardId));
                            yield return new WaitForSeconds(context.TickDelaySeconds);
                            break;
                        }
                        if (step.EffectType == 7)
                        {
                            yield return ShowDialog(context, $"{target.cardName} is starving no more",
                                GetDialogColor(context, step.ActorCardId));
                        }
                        yield return new WaitForSeconds(0.2f);
                    }
                    break;

                case BattleStepType.SatelliteTick:
                    if (actor != null)
                    {
                        AttackAnimations animations = context.AttackComponent?.attackAnimations;
                        LogEffectTickAnimation("start", "SatelliteTick", context, step, actor, step.Amount, animations);
                        if (animations != null)
                        {
                            yield return animations.PlaySatelliteAnimation(actor.transform);
                        }
                        else
                        {
                            LogEffectTickAnimation("missing-animations", "SatelliteTick", context, step, actor, step.Amount, animations);
                        }

                        if (!string.IsNullOrEmpty(step.Note))
                        {
                            yield return ShowDialog(context, step.Note, GetDialogColor(context, step.ActorCardId));
                        }

                        LogEffectTickAnimation("finish", "SatelliteTick", context, step, actor, step.Amount, animations);
                        yield return new WaitForSeconds(0.2f);
                    }
                    else
                    {
                        LogEffectTickAnimation("skipped", "SatelliteTick", context, step, actor, step.Amount, null);
                    }
                    break;

                case BattleStepType.OngoingActionStarted:
                    break;

                case BattleStepType.OngoingActionProgress:
                    yield return PlayOngoingActionProgress(context, step, actor, target);
                    break;

                case BattleStepType.OngoingActionResolved:
                    yield return PlayOngoingActionResolved(context, step, actor, target);
                    break;

                case BattleStepType.OngoingActionCancelled:
                    if (!string.IsNullOrEmpty(step.Note))
                    {
                        yield return ShowDialog(context, step.Note, GetDialogColor(context, step.ActorCardId));
                    }
                    break;

                case BattleStepType.Damage:
                    if (target != null && ShouldPlayStandaloneDamage(step))
                    {
                        bool isPlayerTarget = target.cardId == context.PlayerCardId;
                        switch (step.EffectType)
                        {
                            case 1: yield return PlaySingleBleedAnimation(context, target, step.Amount, isPlayerTarget); break;
                            case 16: yield return PlayBurnAnimation(context, target, step.Amount, isPlayerTarget); break;
                            case 4: yield return PlayExposureAnimation(context, target, step.Amount, isPlayerTarget); break;
                            case 24: yield return PlayPoisonAnimation(context, target, step.Amount, isPlayerTarget); break;
                            default:
                                yield return BattleValuePlayback.PlayDamage(target, step.Amount, isPlayerTarget,
                                    context.CardAnimator, context.PlayerLifeBar, context.EnemyLifeBar);
                                break;
                        }
                        if (step.EffectType == 1 || step.EffectType == 16 || step.EffectType == 4 || step.EffectType == 24)
                            yield return new WaitForSeconds(context.TickDelaySeconds);
                    }
                    break;

                case BattleStepType.Heal:
                    if (
                        target != null
                        && step.EffectType == 7
                    )
                    {
                        AttackAnimations animations = context.AttackComponent?.attackAnimations;
                        if (animations != null)
                        {
                            yield return animations.PlayFamineContinueAnimation(target.transform);
                        }

                        yield return BattleValuePlayback.PlayHeal(
                            target,
                            step.Amount,
                            target.cardId == context.PlayerCardId,
                            context.CardAnimator,
                            context.PlayerLifeBar,
                            context.EnemyLifeBar
                        );

                        if (!string.IsNullOrEmpty(step.Note))
                        {
                            yield return ShowDialog(context, step.Note, GetDialogColor(context, target.cardId));
                        }
                    }
                    break;

                case BattleStepType.Death:
                default:
                    break;
            }
        }

        if (!string.IsNullOrEmpty(context.CompletionDialog))
        {
            yield return ShowDialog(context, context.CompletionDialog, Color.black);
        }

        if (context.ResetCardsAfterPlayback)
        {
            ResetCardsAfterPlayback(context);
        }

        if (context.FinalDelaySeconds > 0f)
        {
            yield return new WaitForSeconds(context.FinalDelaySeconds);
        }
    }

    private static IEnumerator ExecuteAttackAnimation(
        BattleTimelinePlaybackContext context,
        Kard attacker,
        Kard defender,
        int attackId,
        int damage,
        int healAmount,
        bool isPlayerAttack,
        int attackerSelfDamage,
        List<Dictionary<string, object>> effectsApplied,
        string attackResult,
        List<Dictionary<string, object>> attackerEffects)
    {
        Color attackColor = GetDialogColor(context, attacker.cardId);
        var attackContext = new AttackExecutionContext(
            attacker,
            defender,
            damage,
            healAmount,
            isPlayerAttack,
            attackerSelfDamage,
            context.AttackComponent != null ? context.AttackComponent.attackAnimations : null,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar,
            message => ShowDialog(context, message, attackColor),
            effectsApplied,
            attackResult,
            attackerEffects
        );

        yield return AttackRegistry.Execute(attackId, attackContext);
    }

    private static IEnumerator PlayBlockAnimation(BattleTimelinePlaybackContext context, Kard card, int? blockedBy)
    {
        Color dialogColor = GetDialogColor(context, card.cardId);
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        if (animations == null)
        {
            yield return ShowDialog(context, $"{card.cardName} cannot attack!", dialogColor);
            yield break;
        }

        switch (blockedBy)
        {
            case 2:
                yield return ShowDialog(context, $"{card.cardName} practizes asceticism...", dialogColor);
                break;

            case 3:
            case 27:
                yield return animations.PlaySleepAnimation(card.transform);
                yield return ShowDialog(context, $"{card.cardName} is sleeping...", dialogColor);
                break;

            case 8:
                yield return animations.PlayElectricityAnimation(card.transform);
                yield return ShowDialog(context, $"{card.cardName} cannot move", dialogColor);
                break;

            case 9:
                yield return animations.PlayTetherAnimation(card.transform);
                yield return ShowDialog(context, $"{card.cardName} is locked", dialogColor);
                break;

            case 12:
                yield return animations.PlayBlocadeWaitAnimation(card.transform);
                yield return ShowDialog(context, "The blockade holds strong", dialogColor);
                break;

            case 26:
                yield return animations.PlayCurseStartAnimation(card.transform);
                yield return ShowDialog(context, $"{card.cardName} has bad luck attacking", dialogColor);
                break;

            default:
                yield return ShowDialog(context, $"{card.cardName} cannot attack!", dialogColor);
                break;
        }
    }

    private static IEnumerator PlaySelfDamageAnimation(
        BattleTimelinePlaybackContext context,
        Kard card,
        int damage,
        bool isPlayerCard)
    {
        yield return BattleValuePlayback.PlayDamage(
            card,
            damage,
            isPlayerCard,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar
        );

        yield return ShowDialog(context, $"{card.cardName} is hurt!", GetDialogColor(context, card.cardId));
    }

    private static IEnumerator PlayBurnAnimation(BattleTimelinePlaybackContext context, Kard card, int damage, bool isPlayerCard)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        LogEffectTickAnimation("start", "BurnTick", context, null, card, damage, animations);
        if (animations != null)
        {
            yield return animations.PlayBurnContinueAnimation(card.transform);
        }
        else
        {
            LogEffectTickAnimation("missing-animations", "BurnTick", context, null, card, damage, animations);
        }

        yield return BattleValuePlayback.PlayDamage(
            card,
            damage,
            isPlayerCard,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar
        );

        yield return ShowDialog(context, $"{card.cardName} is on fire!", GetDialogColor(context, card.cardId));
        LogEffectTickAnimation("finish", "BurnTick", context, null, card, damage, animations);
    }

    private static IEnumerator PlaySingleBleedAnimation(BattleTimelinePlaybackContext context, Kard card, int damage, bool isPlayerCard)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        LogEffectTickAnimation("start", "BleedTick", context, null, card, damage, animations);
        if (animations != null)
        {
            yield return animations.PlayBleedContinueAnimation(card.transform, damage);
        }
        else
        {
            LogEffectTickAnimation("missing-animations", "BleedTick", context, null, card, damage, animations);
        }

        yield return BattleValuePlayback.PlayDamage(
            card,
            damage,
            isPlayerCard,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar
        );

        yield return ShowDialog(context, $"{card.cardName} is bleeding!", GetDialogColor(context, card.cardId));
        LogEffectTickAnimation("finish", "BleedTick", context, null, card, damage, animations);
    }

    private static IEnumerator PlayExposureAnimation(BattleTimelinePlaybackContext context, Kard card, int damage, bool isPlayerCard)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        LogEffectTickAnimation("start", "ExposureTick", context, null, card, damage, animations);

        if (damage <= 0)
        {
            LogEffectTickAnimation("skipped", "ExposureTick", context, null, card, damage, animations);
            yield break;
        }

        if (animations != null)
        {
            yield return animations.PlayExposureAnimation(card.transform);
        }
        else
        {
            LogEffectTickAnimation("missing-animations", "ExposureTick", context, null, card, damage, animations);
        }

        yield return BattleValuePlayback.PlayDamage(
            card,
            damage,
            isPlayerCard,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar
        );

        yield return ShowDialog(context, $"{card.cardName} is irradiated", GetDialogColor(context, card.cardId));
        LogEffectTickAnimation("finish", "ExposureTick", context, null, card, damage, animations);
    }

    private static IEnumerator PlayPoisonAnimation(BattleTimelinePlaybackContext context, Kard card, int damage, bool isPlayerCard)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        LogEffectTickAnimation("start", "PoisonTick", context, null, card, damage, animations);

        if (animations != null)
        {
            yield return animations.PlayPoisonContinueAnimation(card.transform);
        }
        else
        {
            LogEffectTickAnimation("missing-animations", "PoisonTick", context, null, card, damage, animations);
        }

        yield return BattleValuePlayback.PlayDamage(
            card,
            damage,
            isPlayerCard,
            context.CardAnimator,
            context.PlayerLifeBar,
            context.EnemyLifeBar
        );

        yield return ShowDialog(context, $"{card.cardName} is poisoned!", GetDialogColor(context, card.cardId));
        LogEffectTickAnimation("finish", "PoisonTick", context, null, card, damage, animations);
    }

    private static IEnumerator PlayEffectTriggeredAnimation(
        BattleTimelinePlaybackContext context,
        Kard card,
        int effectType
    )
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        if (effectType == 2)
        {
            if (animations != null)
            {
                yield return animations.PlayConfusionHurtItselfAnimation(card.transform);
            }
            else
            {
                Debug.LogWarning(
                    $"[ASCETICISM_HIT_ANIM] Missing animations for {card.cardName}({card.cardId})"
                );
            }
            yield break;
        }

        if (effectType != 17)
        {
            Debug.LogWarning(
                $"[EFFECT_TRIGGERED_ANIM] Unsupported effect type {effectType} for {card.cardName}({card.cardId})"
            );
            yield break;
        }

        if (animations != null)
        {
            yield return animations.PlayConfusionDecisionAnimation(card.transform);
        }
        else
        {
            Debug.LogWarning(
                $"[CONFUSION_DECISION_ANIM] Missing animations for {card.cardName}({card.cardId})"
            );
        }

        yield return ShowDialog(context, $"{card.cardName} is confused. Screw the plan!", GetDialogColor(context, card.cardId));
    }

    private static void LogEffectTickAnimation(
        string phase,
        string tickType,
        BattleTimelinePlaybackContext context,
        BattleStep step,
        Kard card,
        int amount,
        AttackAnimations animations)
    {
        string actorId = step != null ? step.ActorCardId : card?.cardId;
        string targetId = step != null ? step.TargetCardId : null;
        string cardName = card != null ? card.cardName : "none";
        string cardId = card != null ? card.cardId : (actorId ?? "none");
        bool hasAttackComponent = context?.AttackComponent != null;
        bool hasAnimations = animations != null;
        string boardSide = context != null && card != null && card.cardId == context.PlayerCardId ? "player" : "enemy";

        string message =
            $"[EFFECT_TICK_ANIM] phase={phase}, type={tickType}, card={cardName}({cardId}), side={boardSide}, amount={amount}, actorId={actorId ?? "none"}, targetId={targetId ?? "none"}, hasAttackComponent={hasAttackComponent}, hasAnimations={hasAnimations}";

        if (string.Equals(phase, "missing-animations", StringComparison.OrdinalIgnoreCase))
        {
            Debug.LogWarning(message);
        }
        else
        {
            Debug.Log(message);
        }
    }

    private static IEnumerator PlayOngoingActionProgress(
        BattleTimelinePlaybackContext context,
        BattleStep step,
        Kard actor,
        Kard target)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        string actionType = step.ActionType ?? string.Empty;

        if (string.Equals(actionType, "siege", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null && target != null)
            {
                yield return animations.PlaySiegeContinueAnimation(actor.transform, target.transform);
            }
        }
        else if (string.Equals(actionType, "doubleEnvelopment", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayDoubleEnvelopmentWaitAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "artInspiration", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayArtInspirationWaitAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "autoportrait", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayAutoportraitAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "buffaloHorns", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayBuffaloHornsContinueAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "flintlockPistol", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayFlintlockPistolLoadingAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "trident", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayTridentAimAnimation(actor.transform);
            }
        }

        if (!string.IsNullOrEmpty(step.Note))
        {
            yield return ShowDialog(context, step.Note, GetDialogColor(context, step.ActorCardId));
        }
    }

    private static IEnumerator PlayOngoingActionResolved(
        BattleTimelinePlaybackContext context,
        BattleStep step,
        Kard actor,
        Kard target)
    {
        AttackAnimations animations = context.AttackComponent?.attackAnimations;
        string actionType = step.ActionType ?? string.Empty;
        Color dialogColor = GetDialogColor(context, step.ActorCardId);

        if (string.Equals(actionType, "siege", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && target != null)
            {
                yield return animations.PlaySiegeEndAnimation(target.transform);
            }
        }
        else if (string.Equals(actionType, "doubleEnvelopment", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && target != null)
            {
                yield return animations.PlayDoubleEnvelopAttackAnimation(target.transform);
            }
        }
        else if (string.Equals(actionType, "artInspiration", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayArtInspirationEndAnimation(actor.transform);
                yield return ShowDialog(context, $"{actor.cardName} finished his creation", dialogColor);
            }

            bool targetAsleep = step.AttackResult == "target-asleep";
            if (animations != null && target != null)
            {
                if (targetAsleep)
                {
                    yield return animations.PlayAnimationNotEffective(target.transform);
                }
                else
                {
                    yield return animations.PlayArtInspirationEndEnemyAnimation(target.transform);
                    yield return ShowDialog(context, $"{target.cardName} is impressed by masterpiece", dialogColor);
                }
            }

            if (animations != null && actor != null && target != null && !targetAsleep)
            {
                yield return animations.PlayArtInspirationEndAttackAnimation(actor.transform, target.transform);
            }
        }
        else if (string.Equals(actionType, "autoportrait", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null)
            {
                yield return animations.PlayAutoportraitFinishAnimation(actor.transform);
            }
        }
        else if (string.Equals(actionType, "buffaloHorns", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null && target != null)
            {
                yield return animations.PlayBuffaloHornsEndAnimation(actor.transform, target.transform);
            }
        }
        else if (string.Equals(actionType, "flintlockPistol", StringComparison.OrdinalIgnoreCase))
        {
            bool hit = string.Equals(step.AttackResult, "hit", StringComparison.OrdinalIgnoreCase);
            if (animations != null && actor != null && target != null)
            {
                yield return animations.PlayFlintlockPistolShotAnimation(actor.transform, target.transform, hit);
            }
        }
        else if (string.Equals(actionType, "trident", StringComparison.OrdinalIgnoreCase))
        {
            if (animations != null && actor != null && target != null)
            {
                yield return animations.PlayTridentHitAnimation(actor.transform, target.transform);
            }
        }

        if (!string.IsNullOrEmpty(step.Note))
        {
            yield return ShowDialog(context, step.Note, dialogColor);
        }
    }

    private static bool ShouldPlayStandaloneDamage(BattleStep step)
    {
        return !string.Equals(step.Source, "attack", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerator RemoveEndedEffectIcon(
        BattleTimelinePlaybackContext context,
        Kard card,
        int effectType)
    {
        if (context == null || card == null || effectType == 0)
        {
            yield break;
        }

        yield return BattleEffectPlayback.RemoveEffectIconOnly(
            card,
            effectType,
            card.cardId == context.PlayerCardId,
            context.AttackComponent
        );
    }

    private static void ResetCardsAfterPlayback(BattleTimelinePlaybackContext context)
    {
        if (context.CardAnimator == null || context.PlayerCard == null || context.EnemyCard == null)
        {
            return;
        }

        Vector3 playerBoardPos =
            context.PlayerBoard != null
                ? context.PlayerBoard.transform.position
                : context.PlayerCard.transform.position;
        Vector3 enemyBoardPos =
            context.EnemyBoard != null
                ? context.EnemyBoard.transform.position
                : context.EnemyCard.transform.position;

        if (context.CoroutineHost != null)
        {
            context.CoroutineHost.StartCoroutine(
                context.CardAnimator.ResetCardPosition(context.PlayerCard, playerBoardPos, Quaternion.identity)
            );
            context.CoroutineHost.StartCoroutine(
                context.CardAnimator.ResetCardPosition(context.EnemyCard, enemyBoardPos, Quaternion.identity)
            );
            return;
        }
    }

    private static Kard GetCardById(BattleTimelinePlaybackContext context, string cardId)
    {
        if (string.IsNullOrEmpty(cardId))
        {
            return null;
        }

        if (string.Equals(cardId, context.PlayerCardId, StringComparison.Ordinal))
        {
            return context.PlayerCard;
        }

        if (string.Equals(cardId, context.EnemyCardId, StringComparison.Ordinal))
        {
            return context.EnemyCard;
        }

        return null;
    }

    private static int GetAttackDamageFromTimeline(
        List<BattleStep> steps,
        int attackIndex,
        string attackerCardId,
        string defenderCardId)
    {
        for (int i = attackIndex + 1; i < steps.Count; i++)
        {
            BattleStep next = steps[i];
            if (next == null)
            {
                continue;
            }

            if (next.Type == BattleStepType.Attack)
            {
                break;
            }

            if (
                next.Type == BattleStepType.Damage
                && string.Equals(next.ActorCardId, attackerCardId, StringComparison.Ordinal)
                && string.Equals(next.TargetCardId, defenderCardId, StringComparison.Ordinal)
                && string.Equals(next.Source, "attack", StringComparison.OrdinalIgnoreCase)
            )
            {
                return next.Amount;
            }
        }

        return 0;
    }

    private static int GetAttackHealFromTimeline(List<BattleStep> steps, int attackIndex, string attackerCardId)
    {
        for (int i = attackIndex + 1; i < steps.Count; i++)
        {
            BattleStep next = steps[i];
            if (next == null)
            {
                continue;
            }

            if (next.Type == BattleStepType.Attack)
            {
                break;
            }

            if (
                next.Type == BattleStepType.Heal
                && string.Equals(next.ActorCardId, attackerCardId, StringComparison.Ordinal)
                && string.Equals(next.Source, "attack", StringComparison.OrdinalIgnoreCase)
            )
            {
                return next.Amount;
            }
        }

        return 0;
    }

    private static int FindAttackSelfDamageStep(List<BattleStep> steps, int attackIndex, string attackerCardId)
    {
        for (int i = attackIndex + 1; i < steps.Count; i++)
        {
            BattleStep next = steps[i];
            if (next == null)
            {
                continue;
            }

            if (next.Type == BattleStepType.Attack || next.Type == BattleStepType.Death)
            {
                break;
            }

            if (
                next.Type == BattleStepType.SelfDamage
                && next.Amount > 0
                && string.Equals(next.ActorCardId, attackerCardId, StringComparison.Ordinal)
                && string.Equals(next.TargetCardId, attackerCardId, StringComparison.Ordinal)
                && string.Equals(next.Source, "attack", StringComparison.OrdinalIgnoreCase)
            )
            {
                return i;
            }
        }

        return -1;
    }

    private static Color GetDialogColor(BattleTimelinePlaybackContext context, string cardId)
    {
        if (!string.IsNullOrEmpty(cardId))
        {
            if (cardId == context.PlayerCardId)
                return Color.blue;
            if (cardId == context.EnemyCardId)
                return Color.red;
        }

        return Color.black;
    }

    internal static void SetDialogText(TMP_Text dialogText, string message, Color color)
    {
        if (dialogText != null)
        {
            dialogText.text = message ?? string.Empty;
            dialogText.color = color;
        }
    }

    private static IEnumerator ShowDialog(BattleTimelinePlaybackContext context, string message, Color color)
    {
        SetDialogText(context.DialogText, message, color);

        if (context.DialogDelaySeconds > 0f)
        {
            yield return new WaitForSeconds(context.DialogDelaySeconds);
        }
    }
}
