using System.Collections;
using UnityEngine;

/// <summary>
/// Attack ID 102: Lightning Offensive.
/// A speed advantage helps the offensive succeed. A failed offensive hurts the attacker.
/// </summary>
public class Attack102Handler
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
        string attackResult = null
    )
    {
        bool tooSlow = attackResult == "too-slow";
        bool blitz = attackResult == "blitz";

        if (string.IsNullOrEmpty(attackResult))
        {
            blitz = damage > 0;
            tooSlow = attackerSelfDamage > 0;
        }

        yield return showDialog($"{attacker.cardName} uses {AttackRegistry.GetAttackName(102)}");

        if (tooSlow)
        {
            yield return animations.PlayAnimationNotEffective(defender.transform);

            if (attackerSelfDamage > 0)
            {
                yield return BattleValuePlayback.PlayDamage(
                    attacker,
                    attackerSelfDamage,
                    isMyAttack,
                    cardAnimator,
                    playerLifeBar,
                    enemyLifeBar
                );
            }

            yield return showDialog("Too slow");
            yield break;
        }

        yield return animations.PlayBlitzkriegAnimation(attacker.transform, defender.transform);

        if (blitz && damage > 0)
        {
            yield return BattleValuePlayback.PlayDamage(
                defender,
                damage,
                !isMyAttack,
                cardAnimator,
                playerLifeBar,
                enemyLifeBar
            );
        }

        yield return showDialog("The offensive breaks through!");
    }
}
