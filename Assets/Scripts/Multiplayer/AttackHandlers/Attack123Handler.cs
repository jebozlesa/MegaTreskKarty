using System.Collections;
public class Attack123Handler
{
    public static IEnumerator Execute(
        Kard attacker,
        Kard defender,
        AttackAnimations animations,
        System.Func<string, IEnumerator> showDialog,
        string attackResult = null)
    {
        yield return showDialog($"{attacker.cardName} uses Curse");
        yield return animations.PlayCurseAnimation(attacker.transform, defender.transform);
        if (attackResult == "no_effect")
        {
            yield return animations.PlayAnimationNotEffective(defender.transform);
            yield return showDialog("Curse has no effect");
            yield break;
        }
        yield return showDialog($"{attacker.cardName} curses the enemy");
    }
}
