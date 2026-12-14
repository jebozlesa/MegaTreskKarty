using System.Collections;

/// <summary>
/// Attack ID 41: Experiment
/// Bilateral random damage plus attacker KNO +2 via shared stat playback.
/// </summary>
public class Attack41Handler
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
        System.Func<string, IEnumerator> showDialog
    )
    {
        yield return showDialog($"{attacker.cardName} uses Experiment");
        yield return animations.PlayExperimentAnimation(attacker.transform);

        yield return BattleValuePlayback.PlaySimultaneousDamage(
            attacker, defender, damage, attackerSelfDamage, isMyAttack, cardAnimator, playerLifeBar, enemyLifeBar);

        yield return showDialog($"{attacker.cardName} is trying something");
    }
}
