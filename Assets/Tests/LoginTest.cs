using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public class LoginTest
{
    private static readonly Type LoginType = Type.GetType("PlayFabManagerLogin, Assembly-CSharp", true);
    private static readonly Type ErrorType = Type.GetType("PlayFab.PlayFabError, PlayFab", true);
    private Scene loginScene;
    private Component login;
    private Component testAudio;

    [TestCase("", "player123", "secret1", "Enter your email.")]
    [TestCase("not-an-email", "player123", "secret1", "Enter a valid email address.")]
    [TestCase("Player <player@example.com>", "player123", "secret1", "Enter a valid email address.")]
    [TestCase("player@example.com", "", "secret1", "Enter a username.")]
    [TestCase("player@example.com", "two words", "secret1", "no spaces!")]
    [TestCase("player@example.com", "player123 ", "secret1", "no spaces!")]
    [TestCase("player@example.com", "ab", "secret1", "Username needs 3-20 characters.")]
    [TestCase("player@example.com", "abcdefghijklmnopqrstu", "secret1", "Username needs 3-20 characters.")]
    [TestCase("player@example.com", "player123", "", "Enter a password.")]
    [TestCase("player@example.com", "player123", "short", "Password needs 6-100 characters.")]
    [TestCase("player+test@example.com", "abc", " 1234 ", null)]
    public void RegistrationValidatesKnownRules(string email, string username, string password, string expected)
    {
        Assert.AreEqual(expected, Validate(email, username, password));
    }

    [Test]
    public void RegistrationChecksTheUpperLimits()
    {
        string username = new string('a', 20);
        Assert.IsNull(Validate("player@example.com", username, new string('p', 100)));
        Assert.AreEqual("Password needs 6-100 characters.", Validate("player@example.com", username, new string('p', 101)));
    }

    [TestCase("EmailAddressNotAvailable", null, "Email already in use. Log in or reset your password.")]
    [TestCase("UsernameNotAvailable", null, "Username taken. Try another.")]
    [TestCase("InvalidParams", "Username", "Username has invalid characters. Try letters and numbers.")]
    [TestCase("InvalidParams", "email", "Enter a valid email address.")]
    [TestCase("InvalidParams", "Password", "Choose another password (6-100 characters).")]
    [TestCase("InvalidParams", "TitleId", "Check your email, username and password.")]
    [TestCase("ConnectionError", null, "Check your connection and try again.")]
    public void RegistrationUsesTypedPlayFabErrors(string code, string field, string expected)
    {
        var method = LoginType.GetMethod("GetRegistrationFailureMessage", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.AreEqual(expected, method.Invoke(null, new[] { MakeError(code, field) }));
    }

    [UnityTest]
    public IEnumerator RegisterButtonShowsTheCauseAndKeepsTheEnteredValues()
    {
        var audioType = Type.GetType("AudioManager, Assembly-CSharp", true);
        FieldInfo audioInstance = audioType.GetField("Instance");
        var previousAudio = (Component)audioInstance.GetValue(null);
        Assert.IsNull(LoginType.GetProperty("Instance").GetValue(null));

        // Loading Login for this test should never use the owner's saved sign-in.
        bool hadEmail = PlayerPrefs.HasKey("email");
        string savedEmail = PlayerPrefs.GetString("email");
        PlayerPrefs.DeleteKey("email");
        try
        {
            yield return SceneManager.LoadSceneAsync("Login", LoadSceneMode.Additive);
            yield return null;
        }
        finally
        {
            if (hadEmail) PlayerPrefs.SetString("email", savedEmail);
        }

        loginScene = SceneManager.GetSceneByName("Login");
        login = (Component)LoginType.GetProperty("Instance").GetValue(null);
        if (previousAudio == null) testAudio = (Component)audioInstance.GetValue(null);
        var panel = (GameObject)ReadField("controlPanel");
        var welcomeBubble = (GameObject)ReadField("messageGandhiBubble");
        var bubble = (GameObject)ReadField("messageStalinBubble");
        var text = (Component)ReadField("messageStalinText");
        var loading = (GameObject)ReadField("loadingImage");
        var email = (Component)ReadField("emailInput");
        var username = (Component)ReadField("usernameInput");
        var password = (Component)ReadField("passwordInput");
        var placeholder = (Component)username.GetType().GetProperty("placeholder").GetValue(username);
        Assert.AreEqual("Username", GetText(placeholder));

        SetText(email, "player@example.com");
        SetText(username, "two words");
        SetText(password, "secret1");
        var register = panel.GetComponentsInChildren<Button>().Single(button =>
            button.onClick.GetPersistentEventCount() > 0 && button.onClick.GetPersistentMethodName(0) == "RegisterButton");
        register.onClick.Invoke();
        Assert.AreEqual("no spaces!", GetText(text));
        Assert.IsFalse(welcomeBubble.activeSelf);
        Assert.IsTrue(bubble.activeInHierarchy);
        Assert.IsTrue(panel.activeInHierarchy);
        Assert.IsFalse(loading.activeSelf);

        SetText(username, "twowords");
        bubble.SetActive(false);
        panel.SetActive(false);
        loading.SetActive(true);
        var onRegisterError = LoginType.GetMethod("OnRegisterError", BindingFlags.Instance | BindingFlags.NonPublic);
        onRegisterError.Invoke(login, new[] { MakeError("EmailAddressNotAvailable", null) });
        Assert.AreEqual("Email already in use. Log in or reset your password.", GetText(text));
        Assert.IsFalse(loading.activeSelf);
        Assert.IsFalse(welcomeBubble.activeSelf);
        Assert.IsTrue(bubble.activeInHierarchy);
        Assert.IsTrue(panel.activeInHierarchy);
        Assert.AreEqual("player@example.com", GetText(email));
        Assert.AreEqual("twowords", GetText(username));
        Assert.AreEqual("secret1", GetText(password));

        yield return null;
        Canvas.ForceUpdateCanvases();
        Assert.IsFalse((bool)text.GetType().GetProperty("isTextOverflowing").GetValue(text));
    }

    [UnityTearDown]
    public IEnumerator UnloadLoginScene()
    {
        if (login != null) UnityEngine.Object.Destroy(login.gameObject);
        if (testAudio != null) UnityEngine.Object.Destroy(testAudio.gameObject);
        if (loginScene.IsValid() && loginScene.isLoaded)
            yield return SceneManager.UnloadSceneAsync(loginScene);
    }

    private object ReadField(string field) => LoginType.GetField(field).GetValue(login);

    private static string GetText(Component component) => (string)component.GetType().GetProperty("text").GetValue(component);

    private static void SetText(Component component, string value) => component.GetType().GetProperty("text").SetValue(component, value);

    private static string Validate(string email, string username, string password)
    {
        var method = LoginType.GetMethod("GetRegistrationInputError", BindingFlags.NonPublic | BindingFlags.Static);
        return (string)method.Invoke(null, new object[] { email, username, password });
    }

    private static object MakeError(string code, string field)
    {
        object error = Activator.CreateInstance(ErrorType);
        FieldInfo errorCode = ErrorType.GetField("Error");
        errorCode.SetValue(error, Enum.Parse(errorCode.FieldType, code));
        if (field != null)
        {
            ErrorType.GetField("ErrorDetails").SetValue(error, new Dictionary<string, List<string>>
            {
                [field] = new List<string> { "SDK validation detail" },
            });
        }
        return error;
    }
}
