using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

public class TutorialOnboardingRegressionTests
{
    [SetUp]
    public void SetUp()
    {
        ClearTutorialSessionState();
    }

    [TearDown]
    public void TearDown()
    {
        ClearTutorialSessionState();
    }

    [Test]
    public void TutorialSessionState_IsScopedToTheCurrentPlayer()
    {
        Type cacheType = RuntimeType("TutorialSessionState");
        Type stateType = RuntimeType("TutorialStateResponse");
        object state = Activator.CreateInstance(stateType);
        stateType.GetField("success").SetValue(state, true);
        stateType.GetField("playerId").SetValue(state, "player-a");

        cacheType.GetMethod("Store").Invoke(null, new[] { "player-a", state });

        object[] matchingArguments = { "player-a", null };
        Assert.IsTrue((bool)cacheType.GetMethod("TryGet").Invoke(null, matchingArguments));
        Assert.AreSame(state, matchingArguments[1]);

        object[] otherArguments = { "player-b", null };
        Assert.IsFalse((bool)cacheType.GetMethod("TryGet").Invoke(null, otherArguments));

        cacheType.GetMethod("Clear").Invoke(null, null);
        matchingArguments[1] = null;
        Assert.IsFalse((bool)cacheType.GetMethod("TryGet").Invoke(null, matchingArguments));
    }

    [Test]
    public void MarketplaceFlow_RestoresAndRequiresTheRealPurchaseAction()
    {
        Type flowType = RuntimeType("MarketplaceTutorialFlow");
        object flow = Activator.CreateInstance(flowType);

        flowType.GetMethod("Restore").Invoke(flow, new object[] { true, true, false });
        Assert.AreEqual("FirstHint", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)ReadProperty(flowType, flow, "CanSelectPack"));

        Assert.AreEqual("open_marketplace", flowType.GetMethod("AcknowledgeInstruction").Invoke(flow, null));
        Assert.AreEqual("SavingFirstHint", ReadProperty(flowType, flow, "Phase").ToString());

        MethodInfo beginTransition = flowType.GetMethod("BeginSecondHintTransition");
        Assert.NotNull(beginTransition);
        Assert.IsTrue((bool)beginTransition.Invoke(flow, new object[] { true, true, true }));
        Assert.AreEqual("BetweenHints", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)ReadProperty(flowType, flow, "CanSelectPack"));

        MethodInfo completeTransition = flowType.GetMethod("CompleteSecondHintTransition");
        Assert.NotNull(completeTransition);
        completeTransition.Invoke(flow, null);
        Assert.AreEqual("SecondHint", ReadProperty(flowType, flow, "Phase").ToString());

        Assert.IsNull(flowType.GetMethod("AcknowledgeInstruction").Invoke(flow, null));
        Assert.AreEqual("AwaitingPackSelection", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsTrue((bool)ReadProperty(flowType, flow, "CanSelectPack"));

        flowType.GetMethod("Restore").Invoke(flow, new object[] { true, false, true });
        Assert.AreEqual("Completed", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)ReadProperty(flowType, flow, "CanSelectPack"));
    }

    [Test]
    public void MarketplaceFirstPurchaseAllowsOnlyWarriorsAndRestoresTheCatalog()
    {
        var root = new GameObject("Marketplace pack test", typeof(RectTransform), typeof(Canvas));
        try
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type tutorialType = RuntimeType("MarketplaceTutorialController");
            Component tutorial = root.AddComponent(tutorialType);
            Button warriors = AddUi<Button>(root, "Warriors");
            Button other = AddUi<Button>(root, "Other pack");
            Image dimmer = AddUi<Image>(root, "Dimmer");
            tutorialType.GetField("firstHintInteractableButton", privateInstance).SetValue(tutorial, AddUi<Button>(root, "Hint"));
            tutorialType.GetField("warriorsPackTile", privateInstance).SetValue(tutorial, warriors.transform);
            tutorialType.GetField("warriorsBuyButton", privateInstance).SetValue(tutorial, warriors);
            tutorialType.GetField("otherPackButtons", privateInstance).SetValue(tutorial, new[] { other });
            tutorialType.GetField("packSelectionDimmer", privateInstance).SetValue(tutorial, dimmer);
            tutorialType.GetField("originalPackInteractability", privateInstance).SetValue(tutorial, new[] { true });
            tutorialType.GetField("originalWarriorsInteractability", privateInstance).SetValue(tutorial, true);

            Type marketType = RuntimeType("MarketplaceManager");
            Component manager = root.AddComponent(marketType);
            GameObject confirmation = AddUi<Image>(root, "Confirmation").gameObject;
            GameObject insufficientBalance = AddUi<Image>(root, "Insufficient balance").gameObject;
            confirmation.SetActive(false);
            insufficientBalance.SetActive(false);
            marketType.GetField("marketplaceTutorialController").SetValue(manager, tutorial);
            marketType.GetField("purchaseConfirmationPanel").SetValue(manager, confirmation);
            marketType.GetField("insolvencyPanel").SetValue(manager, insufficientBalance);
            object state = JsonUtility.FromJson("{\"success\":true,\"gates\":{\"needsFirstPack\":true}}", RuntimeType("TutorialStateResponse"));
            object gates = state.GetType().GetField("gates").GetValue(state);
            gates.GetType().GetField("requiredFirstPackIndex").SetValue(gates, 0);
            marketType.GetField("tutorialState", privateInstance).SetValue(manager, state);
            marketType.GetField("firstPackTutorialActive", privateInstance).SetValue(manager, true);

            object flow = tutorialType.GetField("flow", privateInstance).GetValue(tutorial);
            flow.GetType().GetMethod("Restore").Invoke(flow, new object[] { true, true, true });
            tutorialType.GetMethod("Render", privateInstance).Invoke(tutorial, null);
            Assert.IsFalse(warriors.interactable);
            Assert.IsFalse(other.interactable);
            Assert.IsNull(warriors.GetComponent<Canvas>(), "The pack must stay behind the second hint.");
            tutorialType.GetMethod("AcknowledgeCurrentInstruction").Invoke(tutorial, null);
            Assert.IsTrue(warriors.interactable);
            Assert.IsTrue(dimmer.gameObject.activeSelf);
            Assert.IsTrue(warriors.GetComponent<Canvas>().overrideSorting);
            Assert.IsFalse(other.interactable);

            MethodInfo buy = marketType.GetMethod("StartGenerateCardPack");
            buy.Invoke(manager, new object[] { 1 });
            Assert.IsFalse(confirmation.activeSelf);

            FieldInfo balanceKnown = marketType.GetField("hasCurrencyBalance", privateInstance);
            balanceKnown.SetValue(manager, true);
            buy.Invoke(manager, new object[] { 0 });
            Assert.IsTrue(insufficientBalance.activeSelf);
            Assert.IsFalse(confirmation.activeSelf);
            Assert.IsFalse(dimmer.gameObject.activeSelf, "The tutorial dimmer must release input to the balance notice.");
            Assert.IsFalse(warriors.interactable);
            Assert.IsFalse(other.interactable);
            marketType.GetMethod("CloseInsolvencyPanel").Invoke(manager, null);
            Assert.IsFalse(insufficientBalance.activeSelf);
            Assert.IsTrue(dimmer.gameObject.activeSelf);
            Assert.IsTrue(warriors.interactable);
            Assert.IsFalse(other.interactable);

            balanceKnown.SetValue(manager, false);
            buy.Invoke(manager, new object[] { 0 });
            Assert.IsTrue(confirmation.activeSelf);
            Assert.IsFalse(dimmer.gameObject.activeSelf);
            marketType.GetMethod("CancelPendingPackPurchase").Invoke(manager, null);
            Assert.IsTrue(dimmer.gameObject.activeSelf);
            Assert.IsTrue(warriors.interactable);
            Assert.IsFalse(other.interactable);

            flow.GetType().GetMethod("Restore").Invoke(flow, new object[] { true, false, true });
            tutorialType.GetMethod("Render", privateInstance).Invoke(tutorial, null);
            marketType.GetField("firstPackTutorialActive", privateInstance).SetValue(manager, false);
            Assert.IsFalse(dimmer.gameObject.activeSelf);
            Assert.IsTrue(other.interactable);
            buy.Invoke(manager, new object[] { 1 });
            Assert.IsTrue(confirmation.activeSelf);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static T AddUi<T>(GameObject parent, string name) where T : Component
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(T));
        child.transform.SetParent(parent.transform, false);
        return child.GetComponent<T>();
    }

    [Test]
    public void MainMenuFlow_RequiresIntroBeforeTheMarketplaceDestination()
    {
        Type flowType = RuntimeType("MainMenuTutorialFlow");
        object flow = Activator.CreateInstance(flowType);
        MethodInfo restore = flowType.GetMethod("Restore");
        MethodInfo acknowledge = flowType.GetMethod("AcknowledgeInstruction");
        MethodInfo completeIntroTransition = flowType.GetMethod("CompleteIntroTransition");
        MethodInfo canNavigate = flowType.GetMethod("CanNavigate");

        restore.Invoke(flow, new object[] { true, true, false, false });
        Assert.AreEqual("Marketplace", ReadProperty(flowType, flow, "Target").ToString());
        Assert.AreEqual("IntroInstruction", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)canNavigate.Invoke(flow, new object[] { "Marketplace" }));

        acknowledge.Invoke(flow, null);
        Assert.AreEqual("IntroTransition", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)canNavigate.Invoke(flow, new object[] { "Marketplace" }));

        Assert.IsTrue((bool)completeIntroTransition.Invoke(flow, null));
        Assert.AreEqual("TargetInstruction", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)canNavigate.Invoke(flow, new object[] { "Marketplace" }));

        acknowledge.Invoke(flow, null);
        Assert.AreEqual("AwaitingTarget", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsTrue((bool)canNavigate.Invoke(flow, new object[] { "Marketplace" }));
        Assert.IsFalse((bool)canNavigate.Invoke(flow, new object[] { "Cards" }));
    }

    [Test]
    public void MainMenuFlow_UsesOnlyTheCurrentCanonicalDestination()
    {
        Type flowType = RuntimeType("MainMenuTutorialFlow");
        object flow = Activator.CreateInstance(flowType);
        MethodInfo restore = flowType.GetMethod("Restore");
        MethodInfo acknowledge = flowType.GetMethod("AcknowledgeInstruction");
        MethodInfo completeIntroTransition = flowType.GetMethod("CompleteIntroTransition");
        MethodInfo canNavigate = flowType.GetMethod("CanNavigate");

        restore.Invoke(flow, new object[] { true, false, true, false });
        Assert.AreEqual("Library", ReadProperty(flowType, flow, "Target").ToString());
        Assert.AreEqual("TargetInstruction", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsFalse((bool)completeIntroTransition.Invoke(flow, null));
        acknowledge.Invoke(flow, null);
        Assert.IsTrue((bool)canNavigate.Invoke(flow, new object[] { "Cards" }));
        Assert.IsFalse((bool)canNavigate.Invoke(flow, new object[] { "Game" }));

        restore.Invoke(flow, new object[] { true, false, false, false });
        Assert.AreEqual("RoyalRumble", ReadProperty(flowType, flow, "Target").ToString());
        Assert.AreEqual("TargetInstruction", ReadProperty(flowType, flow, "Phase").ToString());
        acknowledge.Invoke(flow, null);
        Assert.IsTrue((bool)canNavigate.Invoke(flow, new object[] { "Game" }));

        restore.Invoke(flow, new object[] { true, false, false, true });
        Assert.AreEqual("None", ReadProperty(flowType, flow, "Target").ToString());
        Assert.AreEqual("Inactive", ReadProperty(flowType, flow, "Phase").ToString());
        Assert.IsTrue((bool)canNavigate.Invoke(flow, new object[] { "Settings" }));
    }

    [Test]
    public void MainMenuFlow_IgnoresDuplicateOrOutOfOrderAcknowledgements()
    {
        Type flowType = RuntimeType("MainMenuTutorialFlow");
        object flow = Activator.CreateInstance(flowType);
        MethodInfo restore = flowType.GetMethod("Restore");
        MethodInfo acknowledge = flowType.GetMethod("AcknowledgeInstruction");
        MethodInfo completeIntroTransition = flowType.GetMethod("CompleteIntroTransition");

        restore.Invoke(flow, new object[] { true, true, false, false });
        Assert.IsFalse((bool)completeIntroTransition.Invoke(flow, null));

        acknowledge.Invoke(flow, null);
        acknowledge.Invoke(flow, null);
        Assert.AreEqual("IntroTransition", ReadProperty(flowType, flow, "Phase").ToString());

        Assert.IsTrue((bool)completeIntroTransition.Invoke(flow, null));
        Assert.IsFalse((bool)completeIntroTransition.Invoke(flow, null));
        acknowledge.Invoke(flow, null);
        acknowledge.Invoke(flow, null);
        Assert.AreEqual("AwaitingTarget", ReadProperty(flowType, flow, "Phase").ToString());
    }

    [Test]
    public void MarketplaceBootstrap_ShowsResolvedShopBeforeCurrencyLoadingCompletes()
    {
        Type managerType = RuntimeType("MarketplaceManager");
        Type stateType = RuntimeType("TutorialStateResponse");
        Type gatesType = RuntimeType("TutorialGatesDto");
        GameObject managerObject = new GameObject("MarketplaceManagerTest");
        GameObject intro = new GameObject("Intro");
        GameObject shop = new GameObject("Shop");
        GameObject back = new GameObject("Back");

        try
        {
            Component manager = managerObject.AddComponent(managerType);
            managerType.GetField("introScreen").SetValue(manager, intro);
            managerType.GetField("shopScreen").SetValue(manager, shop);
            managerType.GetField("backButton").SetValue(manager, back);

            object state = Activator.CreateInstance(stateType);
            object gates = Activator.CreateInstance(gatesType);
            gatesType.GetField("needsFirstPack").SetValue(gates, true);
            stateType.GetField("gates").SetValue(state, gates);

            MethodInfo applyPresentation = managerType.GetMethod(
                "ApplyResolvedTutorialPresentation",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.NotNull(applyPresentation);
            applyPresentation.Invoke(manager, new[] { state });

            Assert.IsFalse(intro.activeSelf);
            Assert.IsTrue(shop.activeSelf);
            Assert.IsFalse(back.activeSelf);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(managerObject);
            UnityEngine.Object.DestroyImmediate(intro);
            UnityEngine.Object.DestroyImmediate(shop);
            UnityEngine.Object.DestroyImmediate(back);
        }
    }

    [Test]
    public void MarketplaceConfirmOfflineKeepsTheSelectionAndDoesNotBeginPurchase()
    {
        var root = new GameObject("Marketplace test");
        var confirmation = new GameObject("Purchase confirmation");
        confirmation.transform.SetParent(root.transform);
        var popup = new GameObject("Connectivity notice");
        popup.transform.SetParent(root.transform);
        var artworkRect = new Rect(0, 0, 1, 1);
        Sprite firstArtwork = Sprite.Create(Texture2D.whiteTexture, artworkRect, Vector2.zero);
        Sprite secondArtwork = Sprite.Create(Texture2D.whiteTexture, artworkRect, Vector2.zero);
        try
        {
            Component dialog = popup.AddComponent(RuntimeType("ConfirmDialogController"));
            popup.SetActive(false);
            Component gate = root.AddComponent(RuntimeType("OnlineActionGate"));
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            gate.GetType().GetField("dialog", privateInstance).SetValue(gate, dialog);
            bool offline = false;
            gate.GetType().GetField("isOffline", privateInstance).SetValue(gate, (Func<bool>)(() => offline));
            Type marketplace = RuntimeType("MarketplaceManager");
            Component manager = root.AddComponent(marketplace);
            marketplace.GetField("purchaseConfirmationPanel").SetValue(manager, confirmation);
            var balanceObject = new GameObject("Balance", typeof(RectTransform));
            balanceObject.transform.SetParent(root.transform, false);
            Component balance = balanceObject.AddComponent(Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro", true));
            PropertyInfo balanceText = balance.GetType().GetProperty("text");
            balanceText.SetValue(balance, "20");
            marketplace.GetField("loveValue").SetValue(manager, balance);
            marketplace.GetField("hasCurrencyBalance", privateInstance).SetValue(manager, true);
            marketplace.GetField("currentCurrencyBalance", privateInstance).SetValue(manager, 20);
            Image preview = AddUi<Image>(confirmation, "Selected Pack Artwork");
            marketplace.GetField("purchasePackPreview", privateInstance).SetValue(manager, preview);
            var clientPacks = (System.Collections.IList)marketplace.GetField("clientPackPrices").GetValue(manager);
            foreach (object pack in clientPacks)
                Assert.AreEqual(10, pack.GetType().GetField("price").GetValue(pack));
            AssignArtwork(clientPacks[0], firstArtwork);
            AssignArtwork(clientPacks[1], secondArtwork);

            confirmation.SetActive(false);
            foreach (int unavailable in new[] { 4, 5, 6, 99 })
            {
                marketplace.GetMethod("StartGenerateCardPack").Invoke(manager, new object[] { unavailable });
                Assert.IsFalse(confirmation.activeSelf);
                Assert.AreEqual(-1, marketplace.GetField("pendingPackIndex", privateInstance).GetValue(manager));
            }
            marketplace.GetMethod("StartGenerateCardPack").Invoke(manager, new object[] { 0 });
            Assert.IsTrue(confirmation.activeSelf);
            Assert.IsTrue(preview.enabled);
            Assert.AreSame(firstArtwork, preview.sprite);
            Assert.AreEqual("20", balanceText.GetValue(balance));

            offline = true;
            marketplace.GetMethod("ConfirmPendingPackPurchase").Invoke(manager, null);
            Assert.IsTrue(popup.activeSelf);
            Assert.IsTrue(confirmation.activeSelf);
            Assert.AreEqual(0, marketplace.GetField("pendingPackIndex", privateInstance).GetValue(manager));
            Assert.IsFalse((bool)marketplace.GetField("isPurchasingPack", privateInstance).GetValue(manager));
            Assert.AreSame(firstArtwork, preview.sprite);
            Assert.AreEqual("20", balanceText.GetValue(balance));
            dialog.GetType().GetMethod("Confirm").Invoke(dialog, null);
            Assert.IsTrue(confirmation.activeSelf);
            Assert.IsFalse(popup.activeSelf);

            marketplace.GetMethod("CancelPendingPackPurchase").Invoke(manager, null);
            Assert.IsFalse(confirmation.activeSelf);
            Assert.IsFalse(preview.enabled);
            Assert.IsNull(preview.sprite);
            Assert.AreEqual("20", balanceText.GetValue(balance));

            offline = false;
            marketplace.GetMethod("StartGenerateCardPack").Invoke(manager, new object[] { 1 });
            Assert.IsTrue(confirmation.activeSelf);
            Assert.IsTrue(preview.enabled);
            Assert.AreSame(secondArtwork, preview.sprite);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(firstArtwork);
            UnityEngine.Object.DestroyImmediate(secondArtwork);
        }

        void AssignArtwork(object pack, Sprite sprite)
        {
            Image source = AddUi<Image>(root, "Shop Pack");
            source.sprite = sprite;
            pack.GetType().GetField("shopArtwork").SetValue(pack, source);
        }
    }

    [Test]
    public void MarketplacePurchaseIdIsReusedOnlyForTheOriginalPackAndAccount()
    {
        Type marketplace = RuntimeType("MarketplaceManager");
        const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        MethodInfo begin = marketplace.GetMethod("GetOrBeginPurchase", privateStatic);
        MethodInfo clear = marketplace.GetMethod("ClearPendingPurchase", privateStatic);
        string player = Guid.NewGuid().ToString();
        string other = Guid.NewGuid().ToString();
        try
        {
            var first = (string)begin.Invoke(null, new object[] { player, 0 });
            Assert.IsNotEmpty(first);
            Assert.AreEqual(first, begin.Invoke(null, new object[] { player, 0 }));
            Assert.IsNull(begin.Invoke(null, new object[] { player, 1 }));
            Assert.AreNotEqual(first, begin.Invoke(null, new object[] { other, 0 }));
            clear.Invoke(null, new object[] { player });
            Assert.AreNotEqual(first, begin.Invoke(null, new object[] { player, 0 }));
        }
        finally
        {
            clear.Invoke(null, new object[] { player });
            clear.Invoke(null, new object[] { other });
        }
    }

    [Test]
    public void MarketplaceTutorial_UsesApprovedDelayBetweenHints()
    {
        Type controllerType = RuntimeType("MarketplaceTutorialController");
        FieldInfo delayField = controllerType.GetField(
            "HintTransitionDelayMilliseconds",
            BindingFlags.Static | BindingFlags.NonPublic
        );

        Assert.NotNull(delayField);
        Assert.AreEqual(750, delayField.GetRawConstantValue());
    }

    [Test]
    public void ServerFunctionsManager_SourceReferencesTutorialCloudFunctions()
    {
        string source = ReadScript("Networking", "ServerFunctionsManager.cs");

        StringAssert.Contains("GetTutorialState", source);
        StringAssert.Contains("CompleteTutorialStep", source);
        StringAssert.Contains("\"getTutorialState\"", source);
        StringAssert.Contains("\"completeTutorialStep\"", source);
    }

    [Test]
    public void Login_SourceReferencesServerTutorialRoute()
    {
        string source = ReadScript("Login", "PlayFabManagerLogin.cs");

        StringAssert.Contains("LoadTutorialRouteAfterDelay", source);
        StringAssert.Contains("GetTutorialStateAsync(LoggedInPlayerId)", source);
        StringAssert.Contains("SceneManager.LoadScene(mainSceneName)", source);
        StringAssert.DoesNotContain("ResolveSceneForTutorialRoute", source);
        StringAssert.DoesNotContain("marketplaceSceneName", source);
        StringAssert.DoesNotContain("librarySceneName", source);
    }

    [Test]
    public void MarketplaceAndLibrary_ReturnToMainAfterTheirTutorialMilestones()
    {
        string marketplace = ReadScript("Marketplace", "MarketplaceManager.cs");
        string library = ReadScript("Tutorial", "LibraryTutorialController.cs");

        StringAssert.Contains("postTutorialSceneName = \"Main\"", marketplace);
        StringAssert.Contains("SceneManager.LoadScene(postTutorialSceneName)", marketplace);
        StringAssert.Contains("postTutorialSceneName = \"Main\"", library);
        StringAssert.Contains("SceneManager.LoadScene(postTutorialSceneName)", library);
        StringAssert.DoesNotContain("librarySceneName", marketplace);
    }

    [Test]
    public void RuntimeScripts_DoNotUseOldTutorialPlayerPrefsFlags()
    {
        string scriptsRoot = Path.Combine(Application.dataPath, "Scripts");
        string[] scripts = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);

        foreach (string script in scripts)
        {
            string source = File.ReadAllText(script);
            Assert.False(
                source.Contains("HasCompletedTutorial"),
                $"{script} still references an old local tutorial flag."
            );
        }
    }

    [Test]
    public void MarketplaceTutorial_UsesSessionStateAndServerVerifiedPurchase()
    {
        string marketplace = ReadScript("Marketplace", "MarketplaceManager.cs");
        string controller = ReadScript("Tutorial", "MarketplaceTutorialController.cs");
        string service = ReadScript("Tutorial", "TutorialService.cs");
        string album = ReadScript("Album.cs");
        string logout = ReadScript("PlayerSessionLogout.cs");
        string legacyPresenter = Path.Combine(
            Application.dataPath,
            "Scripts",
            "Tutorial",
            "MarketplaceTutorial.cs"
        );

        StringAssert.Contains("GetCurrentPlayerStateAsync()", marketplace);
        StringAssert.Contains("RefreshCurrentPlayerStateAsync()", marketplace);
        StringAssert.Contains("safeCardDeckState == true", marketplace);
        StringAssert.DoesNotContain("TutorialConstants.BuyFirstPack", marketplace);
        StringAssert.Contains("TutorialConstants.OpenMarketplace", controller);
        StringAssert.DoesNotContain("GetComponentInChildren", controller);
        StringAssert.DoesNotContain("RemoveAllListeners", controller);
        StringAssert.Contains("firstHintAcknowledgeButton", controller);
        StringAssert.Contains("secondHintAcknowledgeButton", controller);
        StringAssert.Contains("TutorialSessionState.TryGet", service);
        StringAssert.DoesNotContain("ShouldShowFlow(", service);
        StringAssert.DoesNotContain("public bool HasCompletedStep(", service);
        StringAssert.Contains("GetCurrentPlayerStateAsync()", album);
        StringAssert.Contains("TutorialSessionState.Clear()", logout);
        Assert.IsFalse(File.Exists(legacyPresenter), "Legacy MarketplaceTutorial presenter must be removed.");
    }

    [Test]
    public void MarketplaceScene_UsesTheActionGatedControllerWithoutLegacyCallbacks()
    {
        string scene = ReadAsset("Scenes", "Marketplace.unity").Replace("\r\n", "\n");
        string tutorialPanelPrefab = ReadAsset("Prefabs", "TutorialPanel.prefab");

        StringAssert.Contains("guid: 8ef8dcd6cf14446695667ece16f13d60", scene);
        string firstHintButton = AssertTutorialButtonReference(
            scene,
            "firstHintAcknowledgeButton"
        );
        AssertTutorialButtonReference(scene, "secondHintAcknowledgeButton");
        AssertComponentReferencesGameObject(
            scene,
            "firstHintInteractableButton",
            firstHintButton,
            "4e29b1a8efbd4b44bb3f3716e73f07ff"
        );
        StringAssert.DoesNotContain("m_Name: TutorialPanel1Btn", scene);
        StringAssert.DoesNotContain("m_Name: TutorialPanel2Btn", scene);
        StringAssert.DoesNotContain("MarketplaceTutorial, Assembly-CSharp", scene);
        StringAssert.DoesNotContain("guid: e9ac9957ad63b7b41acdc36df4e1179b", scene);
        StringAssert.DoesNotContain("MarketplaceTutorial, Assembly-CSharp", tutorialPanelPrefab);
    }

    [Test]
    public void MarketplaceWarriorsFocusUsesTheExistingTileAndPackZeroAction()
    {
        string scene = ReadAsset("Scenes", "Marketplace.unity").Replace("\r\n", "\n");
        string tileId = ReadReferencedFileId(scene, "warriorsPackTile");
        string tile = ReadYamlObject(scene, "--- !u!224 &" + tileId);
        string tileObjectId = ReadReferencedFileId(tile, "m_GameObject");
        StringAssert.Contains("m_Name: CardDeckPanelWarriors", ReadYamlObject(scene, "--- !u!1 &" + tileObjectId));
        string buy = ReadYamlObject(scene, "--- !u!114 &" + ReadReferencedFileId(scene, "warriorsBuyButton"));
        string buyObjectId = ReadReferencedFileId(buy, "m_GameObject");
        string sameComponent = @"(?:(?!^--- !u!)[\s\S])*?";
        StringAssert.IsMatch(@"(?m)m_GameObject: \{fileID: " + buyObjectId + @"\}" + sameComponent
            + @"m_MethodName: StartGenerateCardPack" + sameComponent + @"m_IntArgument: 0\b", scene);
        StringAssert.Contains("m_Name: FirstPackSelectionDimmer", scene);
        StringAssert.Contains("Choose the Warriors pack to start.", scene);
    }

    private static Type RuntimeType(string name)
    {
        Type type = Type.GetType(name + ", Assembly-CSharp");
        Assert.NotNull(type, name + " must exist in Assembly-CSharp.");
        return type;
    }

    private static object ReadProperty(Type type, object instance, string propertyName)
    {
        PropertyInfo property = type.GetProperty(propertyName);
        Assert.NotNull(property, propertyName + " property was not found.");
        return property.GetValue(instance);
    }

    private static void ClearTutorialSessionState()
    {
        Type cacheType = Type.GetType("TutorialSessionState, Assembly-CSharp");
        cacheType?.GetMethod("Clear")?.Invoke(null, null);
    }

    [Test]
    public void CardsScene_AlbumTutorialOwnsBothLibraryHintPanels()
    {
        string scene = ReadAsset("Scenes", "Cards.unity").Replace("\r\n", "\n");
        string tutorialRoot = ReadYamlObject(scene, "--- !u!224 &1074998132");
        string hint1 = ReadYamlObject(scene, "--- !u!224 &7741742324158438542");
        string hint2 = ReadYamlObject(scene, "--- !u!224 &1272711093");
        string fittedContentId = ReadReferencedFileId(hint1, "m_Father");
        string fittedContent = ReadYamlObject(scene, "--- !u!224 &" + fittedContentId);
        string safeAreaId = ReadReferencedFileId(fittedContent, "m_Father");
        string safeArea = ReadYamlObject(scene, "--- !u!224 &" + safeAreaId);

        StringAssert.Contains("- {fileID: 7741742324158438542}", fittedContent);
        StringAssert.Contains("- {fileID: 1272711093}", fittedContent);
        Assert.AreEqual(fittedContentId, ReadReferencedFileId(hint2, "m_Father"));
        StringAssert.Contains("m_Father: {fileID: 1074998132}", safeArea);
        StringAssert.Contains("- {fileID: " + safeAreaId + "}", tutorialRoot);
        StringAssert.Contains("m_Father: {fileID: 755544324}", tutorialRoot);
    }

    [Test]
    public void MainMenuTutorial_UsesSessionCacheAndExplicitSceneReferences()
    {
        string controller = ReadScript("Tutorial", "MainMenuTutorialController.cs");

        StringAssert.Contains("TutorialSessionState.TryGet", controller);
        StringAssert.Contains("introHintPanel", controller);
        StringAssert.Contains("introAcknowledgeButton", controller);
        StringAssert.Contains("marketplaceButton", controller);
        StringAssert.Contains("libraryButton", controller);
        StringAssert.Contains("royalRumbleButton", controller);
        StringAssert.Contains("HintTransitionDelayMilliseconds = 750", controller);
        StringAssert.Contains("SceneLoadingOverlay.Hide()", controller);
        StringAssert.Contains("spotlight.Show(targetButton?.transform as RectTransform, null)", controller);
        StringAssert.DoesNotContain("tutorialCanvas", controller);
        StringAssert.DoesNotContain("originalPanelChildStates", controller);
        StringAssert.DoesNotContain("ShowPanelBackdropOnly", controller);
        StringAssert.DoesNotContain("FindFirstObjectByType", controller);
        StringAssert.DoesNotContain("GetComponentInChildren", controller);
    }

    [Test]
    public void MainMenuScene_TutorialAcknowledgementUsesVisibleButtonsOnly()
    {
        string scene = ReadAsset("Scenes", "Main.unity").Replace("\r\n", "\n");

        AssertTutorialButtonReference(scene, "introAcknowledgeButton");
        AssertTutorialButtonReference(scene, "marketplaceAcknowledgeButton");
        AssertTutorialButtonReference(scene, "libraryAcknowledgeButton");
        AssertTutorialButtonReference(scene, "royalRumbleAcknowledgeButton");
        StringAssert.DoesNotContain("m_Name: TutorialPanel1Btn", scene);
        StringAssert.DoesNotContain("m_Name: TutorialPanel2Btn", scene);
        StringAssert.DoesNotContain("m_Name: TutorialPanel3Btn", scene);
        StringAssert.DoesNotContain("m_Name: TutorialPanel4Btn", scene);
    }

    [Test]
    public void MainMenuScene_TutorialBackdropStretchesOutsideTheFittedContent()
    {
        string scene = ReadAsset("Scenes", "Main.unity").Replace("\r\n", "\n");
        string canvas = ReadYamlObject(scene, "--- !u!224 &870165827\n");
        string overlayId = ReadReferencedFileId(scene, "instructionOverlay");
        string overlay = ReadYamlObject(scene, "--- !u!1 &" + overlayId + "\n");
        string overlayRectId = ReadReferencedFileId(overlay, "component");
        string overlayRect = ReadYamlObject(scene, "--- !u!224 &" + overlayRectId + "\n");

        StringAssert.Contains("m_IsActive: 0", overlay);
        StringAssert.Contains("m_Father: {fileID: 870165827}", overlayRect);
        StringAssert.Contains("m_AnchorMin: {x: 0, y: 0}", overlayRect);
        StringAssert.Contains("m_AnchorMax: {x: 1, y: 1}", overlayRect);
        StringAssert.Contains("m_AnchoredPosition: {x: 0, y: 0}", overlayRect);
        StringAssert.Contains("m_SizeDelta: {x: 0, y: 0}", overlayRect);
        StringAssert.Contains("- {fileID: " + overlayRectId + "}", canvas);

        string[] panels = { "259175087", "1235295144", "707984850", "1958337534" };
        string contentId = ReadReferencedFileId(ReadYamlObject(scene, "--- !u!224 &" + panels[0] + "\n"), "m_Father");
        string content = ReadYamlObject(scene, "--- !u!224 &" + contentId + "\n");
        string safeArea = ReadYamlObject(scene, "--- !u!224 &" + ReadReferencedFileId(content, "m_Father") + "\n");
        StringAssert.Contains("m_Father: {fileID: " + overlayRectId + "}", safeArea);
        foreach (string panelId in panels)
            StringAssert.Contains("- {fileID: " + panelId + "}", content);
    }

    private static string ReadScript(params string[] pathParts)
    {
        string[] fullParts = new string[pathParts.Length + 2];
        fullParts[0] = Application.dataPath;
        fullParts[1] = "Scripts";
        pathParts.CopyTo(fullParts, 2);

        string sourcePath = Path.Combine(fullParts);
        Assert.IsTrue(File.Exists(sourcePath), sourcePath + " was not found.");
        return File.ReadAllText(sourcePath);
    }

    private static string ReadAsset(params string[] pathParts)
    {
        string sourcePath = Path.Combine(Application.dataPath, Path.Combine(pathParts));
        Assert.IsTrue(File.Exists(sourcePath), sourcePath + " was not found.");
        return File.ReadAllText(sourcePath);
    }

    private static string ReadYamlObject(string source, string header)
    {
        int start = source.IndexOf(header, System.StringComparison.Ordinal);
        Assert.GreaterOrEqual(start, 0, header + " was not found.");
        int end = source.IndexOf("\n--- !u!", start + header.Length, System.StringComparison.Ordinal);
        return end < 0 ? source.Substring(start) : source.Substring(start, end - start);
    }

    private static string AssertTutorialButtonReference(string scene, string fieldName)
    {
        const string customButtonScriptGuid = "6709565a3468a284ba9ce31c3a081877";
        string componentId = ReadReferencedFileId(scene, fieldName);
        string component = ReadYamlObject(scene, "--- !u!114 &" + componentId);

        StringAssert.Contains("guid: " + customButtonScriptGuid, component);
        StringAssert.Contains("m_Calls: []", component);

        string gameObjectId = ReadReferencedFileId(component, "m_GameObject");
        string gameObject = ReadYamlObject(scene, "--- !u!1 &" + gameObjectId);
        StringAssert.Contains("m_Name: Button", gameObject);
        AssertEnabledButtonOnGameObject(scene, gameObjectId);
        return gameObjectId;
    }

    private static void AssertEnabledButtonOnGameObject(string scene, string gameObjectId)
    {
        const string buttonScriptGuid = "4e29b1a8efbd4b44bb3f3716e73f07ff";
        string gameObjectReference = "m_GameObject: {fileID: " + gameObjectId + "}";
        string[] yamlObjects = scene.Split(
            new[] { "\n--- !u!" },
            StringSplitOptions.None
        );

        foreach (string yamlObject in yamlObjects)
        {
            if (
                yamlObject.Contains("guid: " + buttonScriptGuid)
                && yamlObject.Contains(gameObjectReference)
            )
            {
                StringAssert.Contains("m_Enabled: 1", yamlObject);
                StringAssert.Contains("m_Calls: []", yamlObject);
                return;
            }
        }

        Assert.Fail("Visible tutorial object has no Button component: " + gameObjectId);
    }

    private static void AssertComponentReferencesGameObject(
        string scene,
        string fieldName,
        string expectedGameObjectId,
        string expectedScriptGuid
    )
    {
        string componentId = ReadReferencedFileId(scene, fieldName);
        string component = ReadYamlObject(scene, "--- !u!114 &" + componentId);

        StringAssert.Contains("guid: " + expectedScriptGuid, component);
        StringAssert.Contains("m_Enabled: 1", component);
        Assert.AreEqual(
            expectedGameObjectId,
            ReadReferencedFileId(component, "m_GameObject"),
            fieldName + " must reference the same visible tutorial button."
        );
    }

    private static string ReadReferencedFileId(string source, string fieldName)
    {
        string prefix = fieldName + ": {fileID: ";
        int start = source.IndexOf(prefix, StringComparison.Ordinal);
        Assert.GreaterOrEqual(start, 0, fieldName + " reference was not found.");
        start += prefix.Length;
        int end = source.IndexOf('}', start);
        Assert.Greater(end, start, fieldName + " reference is malformed.");
        string fileId = source.Substring(start, end - start).Trim();
        Assert.AreNotEqual("0", fileId, fieldName + " must be assigned.");
        return fileId;
    }
}
