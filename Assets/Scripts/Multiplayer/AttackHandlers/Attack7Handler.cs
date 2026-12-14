using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Attack ID 7: CarHit
/// Damage: Random (receiver: 3-10, attacker self-damage: 0-5)
/// Effects on RECEIVER (20% each): Sleep (1-3t), Bleed (2-4t, stacks)
/// Effects on ATTACKER recoil (10% each): Sleep (1-3t), Bleed (2-4t, stacks)
/// </summary>
public class Attack7Handler
{
    public static IEnumerator Execute(
        Kard attacker,
        Kard defender,
        int damage,
        int attackerSelfDamage,
        bool isMyAttack,
        AttackAnimations animations,
        MultiplayerCardAnimator cardAnimator,
        HealthBar playerLifeBar,
        HealthBar enemyLifeBar,
        System.Func<string, IEnumerator> showDialog,
        List<Dictionary<string, object>> effectsApplied = null,
        List<Dictionary<string, object>> attackerEffects = null)
    {
        yield return showDialog($"{attacker.cardName} uses CarHit!");
        yield return animations.PlayCarHitAnimation(attacker.transform, defender.transform);
        yield return BattleValuePlayback.PlaySimultaneousDamage(
            attacker, defender, damage, attackerSelfDamage, isMyAttack, cardAnimator, playerLifeBar, enemyLifeBar);
        
        yield return showDialog($"Tresk! hit by {attacker.cardName}'s car");
        
        // [OK] Initial effect animations for DEFENDER (Sleep/Bleed from car crash)
        if (effectsApplied != null && effectsApplied.Count > 0)
        {
            foreach (var effect in effectsApplied)
            {
                string effectType = effect["type"].ToString();
                
                if (effectType == "27") // Knockout
                {
                    Debug.LogWarning($"[STAR] [CARHIT_KO] Defender falls asleep from crash!");
                    yield return animations.PlayKnockoutAnimation(defender.transform);
                    yield return showDialog($"{defender.cardName} knocked out!");
                }
                else if (effectType == "1") // Bleed
                {
                    Debug.LogWarning($"[BLEED] [CARHIT_BLEED] Defender is bleeding from crash!");
                    yield return animations.PlayBleedStartAnimation(defender.transform);
                    yield return showDialog($"{defender.cardName} is bleeding!");
                }
                
                yield return new WaitForSeconds(0.3f);
            }
        }
        
        // [OK] Initial effect animations for ATTACKER RECOIL (Sleep/Bleed from crash damage)
        if (attackerEffects != null && attackerEffects.Count > 0)
        {
            foreach (var effect in attackerEffects)
            {
                string effectType = effect["type"].ToString();
                
                if (effectType == "27") // Knockout
                {
                    Debug.LogWarning($"[STAR][HIT] [CARHIT_RECOIL_KO] Attacker knocked out from recoil!");
                    yield return animations.PlayKnockoutAnimation(attacker.transform);
                    yield return showDialog($"{attacker.cardName} knocked out by recoil!");
                }
                else if (effectType == "1") // Bleed
                {
                    Debug.LogWarning($"[BLEED][HIT] [CARHIT_RECOIL_BLEED] Attacker bleeding from recoil!");
                    yield return animations.PlayBleedStartAnimation(attacker.transform);
                    yield return showDialog($"{attacker.cardName} bleeding from crash!");
                }
                
                yield return new WaitForSeconds(0.3f);
            }
        }
    }
}
