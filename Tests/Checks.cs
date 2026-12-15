using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CompanionParty.Checks;

// Loaded only by the disposable batch-mode player, after the production plugin's Awake.
[BepInPlugin("silverpine.companionparty.checks", "Companion Party checks", "0.1.0")]
[BepInDependency(Plugin.Id)]
[BepInDependency("salt.silverpine.extradebug", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("salt.silverpine.dialogueimpersonator", BepInDependency.DependencyFlags.SoftDependency)]
public sealed partial class Checks : BaseUnityPlugin
{
    private readonly List<string> passed = new();
    private bool rendered;
    private void Check(bool ok, string name)
    { if (!ok) throw new InvalidOperationException(name); passed.Add(name); }
    private static GameObject Inactive(string name) { var go = new GameObject(name); go.SetActive(false); return go; }
    private static string SceneText(NeuralNPC npc) =>
        (string)AccessTools.Method(typeof(Silverpine.ModdingTools.DialoguePromptTransforms), "ApplyText")
            .Invoke(null, new object[] { npc, Silverpine.ModdingTools.DialoguePromptTextSection.Environment, "Scene fixture." });
    private static bool SkipCoinAnimation() => false;
    private static Item Garment(string name, EquipmentSlotType slot, params EquipmentSlotType[] accessoryCoverage)
    {
        var item = new Item(name, "outfit_fixture", "", 1, ItemCategory.Clothing, ItemSound.Cloth, 0,
            new ItemComponent_Clothing(slot, false, ItemComponent_Clothing.ClothingTier.Leather));
        if (accessoryCoverage.Length > 0) item.AddItemComponent(new ItemComponent_Accessory(accessoryCoverage.ToList()));
        return item;
    }

    private void CheckPlayerParity(Player player, Companion p, string label)
    {
        var original = player.equippedItems;
        try
        {
            player.equippedItems = p.Worn.ToDictionary(e => (EquipmentSlotType)e.Slot, e => e.Item);
            var exposed = AccessTools.Method(typeof(Player), "IsExposed");
            bool chest = (bool)exposed.Invoke(player, new object[] { EquipmentSlotType.Chest });
            bool waist = (bool)exposed.Invoke(player, new object[] { EquipmentSlotType.Legs });
            Check(chest == !p.Covered.HasFlag(BodyCoverage.Chest) && waist == !p.Covered.HasFlag(BodyCoverage.Waist) &&
                player.IsNude() == (p.Covered == BodyCoverage.None), "Player and companion coverage agree for " + label);
        }
        finally { player.equippedItems = original; }
    }
    private void CheckConversation(NeuralNPC actor, Companion person, Inventory till)
    {
        ActionQueue.Instance = Inactive("test-turns").AddComponent<ActionQueue>();
        PauseMenuManager.Instance = Inactive("test-pause").AddComponent<PauseMenuManager>();
        PauseMenuManager.Instance.open = false;
        DebugUI.Instance = Inactive("test-debug-menu").AddComponent<DebugUI>();
        SettingsUI.Instance = Inactive("test-language").AddComponent<SettingsUI>();
        InferenceServerSetupHandler.Instance = Inactive("test-offline").AddComponent<InferenceServerSetupHandler>();
        AnimationHelper.Instance = Inactive("test-floater").AddComponent<AnimationHelper>();
        new Harmony("silverpine.companionparty.checks.visuals").Patch(
            AccessTools.Method(typeof(AnimationHelper), nameof(AnimationHelper.SpawnFloatingGoldText)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(SkipCoinAnimation)));
        var box = Inactive("test-conversation").AddComponent<DialogBox>();
        var fields = Traverse.Create(box);
        var buttons = new GameObject("actions", typeof(RectTransform), typeof(CanvasGroup), typeof(VerticalLayoutGroup));
        var root = new GameObject("conversation panel", typeof(RectTransform));
        buttons.transform.SetParent(root.transform, false);
        var prefab = new GameObject("dialogue choice", typeof(RectTransform), typeof(Button));
        new GameObject("label", typeof(RectTransform), typeof(TextMeshProUGUI)).transform.SetParent(prefab.transform, false);
        fields.Field("buttonOptionsLayoutGroup").SetValue(buttons.GetComponent<VerticalLayoutGroup>());
        fields.Field("upperButtonPrefab").SetValue(prefab);
        foreach (string field in new[] { "popOutButton", "pageUpArrow", "pageDownArrow", "talkButton" })
            fields.Field(field).SetValue(new GameObject(field, typeof(RectTransform), typeof(Button)).GetComponent<Button>());
        var group = box.gameObject.AddComponent<CanvasGroup>();
        fields.Field("globalCanvasGroup").SetValue(group);
        var input = new GameObject("input", typeof(RectTransform), typeof(TMP_InputField)).GetComponent<TMP_InputField>();
        fields.Field("inputField").SetValue(input);
        box.gameObject.SetActive(true);
        NeuralNPC.currentActiveDialogNeuralNPC = actor;
        var draw = AccessTools.Method(typeof(DialogBox), "DrawUpperButtons");
        var choices = new List<UpperButtonOption>();
        draw.Invoke(box, new object[] { choices });
        var labels = buttons.GetComponentsInChildren<Button>().Where(b => b.interactable)
            .Select(b => b.GetComponentInChildren<TextMeshProUGUI>().text).ToList();
        Check(labels.Count(s => s == "Travel with me") == 1 && !labels.Contains("Return to your routine"),
            "Native conversation draws one clickable Travel with me button for an unrecruited NPC");
        Check(labels.Contains("Gift gold") && labels.Contains("Gift an item"), "Personal gift controls are visible in the conversation");
        // Recruit through the registered conversation action, with a live NPC
        // routine and the same player/zone data used by the game.
        var hero = Player.Instance;
        hero.playerName = "Tester";
        hero.gameObject.AddComponent<SpriteRenderer>();
        hero.gameObject.AddComponent<Damagable>();
        hero.gameObject.SetActive(true);
        var zone = Inactive("party-test-room").AddComponent<MapZone>();
        zone.zoneName = "Test room";
        Traverse.Create(typeof(MapZone)).Field("registered").GetValue<Dictionary<Vector2Int, MapZone>>()[Vector2Int.zero] = zone;
        actor.gameObject.AddComponent<SpriteRenderer>();
        actor.gameObject.AddComponent<EntityMover>();
        actor.gameObject.AddComponent<PathfindingEntity>();
        var routine = actor.gameObject.AddComponent<NPCRoutineExecutor>();
        routine.currentRoutine = new NPCRoutine("working", "working", "working", Vector2Int.zero);
        actor.gameObject.SetActive(true);
        // The synthetic dialog has no scene portraits to fade on close.
        new Harmony("silverpine.companionparty.checks.close-visuals").Patch(AccessTools.Method(typeof(DialogBox), nameof(DialogBox.CloseBox)),
            prefix: new HarmonyMethod(typeof(Checks), nameof(SkipCoinAnimation)));
        choices.Single(c => c.label == "Travel with me").callback();
        Check(person.Recruited && routine.currentRoutine.id == PartyApi.FollowId, "Travel with me recruits the real NPC into the party");
        draw.Invoke(box, new object[] { choices });
        Check(choices.Any(c => c.label == "Manage gear") && choices.Any(c => c.label == "Return to your routine") &&
            choices.All(c => c.label != "Travel with me"), "Recruited conversation offers gear and dismissal");
        CheckPartyControls(choices, box, actor, person);
        person.Recruited = false;
        // Seed an earlier English line to use the native offline payment path.
        actor.dialogElements.Add(new NeuralNPC.DialogElement { speakerType = SpeakerType.Player, contents = "Good morning." });
        var wallet = Player.Instance.worldInventory.inventory;
        wallet.gold = 100;
        input.SetTextWithoutNotify("*gives you 12 gold as a gift*");
        box.SendInput();
        Check(wallet.gold == 88 && person.Gold == 12 && till.gold == 320, "Native typed gift charges player and credits private purse");
        input.SetTextWithoutNotify("*pays 5 gold for the room*");
        box.SendInput();
        Check(wallet.gold == 83 && person.Gold == 12 && till.gold == 325, "Native typed payment credits shop till");
        if (File.Exists(Path.Combine(Paths.PluginPath, "SaltExtraDebug.dll")))
        {
            var debug = Chainloader.PluginInfos["salt.silverpine.extradebug"].Instance;
            var goldGuard = (BepInEx.Configuration.ConfigEntry<bool>)AccessTools.Field(debug.GetType(), "NoGoldDecreaseEnabled").GetValue(null);
            goldGuard.Value = true;
            input.SetTextWithoutNotify("*gives you 2 gold as a gift*");
            box.SendInput();
            Check(wallet.gold == 83 && person.Gold == 14 && till.gold == 325, "Extra Debug protects player gold while typed gifts still credit the NPC");
            goldGuard.Value = false;
        }
        person.Gold = 0; till.gold = 320;
    }
    private static Button PartyButton(string name) => GameObject.Find("Companion Party UI")
        .GetComponentsInChildren<Button>().Single(b => b.name == name);
    private void ClickPartyButton(string name) => ClickPartyButton(PartyButton(name));
    private void ClickPartyButton(Button b)
    {
        Canvas.ForceUpdateCanvases();
        string name = b.name;
        var rect = (RectTransform)b.transform;
        var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        var pointer = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        bool hit = hits.FirstOrDefault().gameObject?.GetComponentInParent<Button>() == b;
        // In the pre-scene offline checks Unity has performed no graphic draw yet.
        // The separate rendered player requires an actual frontmost raycast.
        if (!rendered && b.targetGraphic.depth == -1)
            hit = rect.rect.width > 0 && rect.rect.height > 0 && b.targetGraphic.raycastTarget &&
                b.targetGraphic.Raycast(point, null) && new Rect(0, 0, Screen.width, Screen.height).Contains(point);
        if (!b.IsInteractable() || !hit)
            throw new InvalidOperationException($"{name} failed pointer hit testing at {point}, rect {rect.rect}, screen {Screen.width}x{Screen.height}, canvas {b.GetComponentInParent<Canvas>().pixelRect}, graphic depth {b.targetGraphic.depth}, interactable {b.IsInteractable()}, hits {string.Join(", ", hits.Select(h => h.gameObject.name))}");
        passed.Add(name + (rendered ? " receives the screen raycast" : " accepts a pointer click"));
        ExecuteEvents.Execute(b.gameObject, pointer, ExecuteEvents.pointerClickHandler);
    }
    private void CheckMenuOnTop(Component menu, Graphic overlapping, RectTransform sample = null)
    {
        Canvas.ForceUpdateCanvases();
        var rect = sample ? sample : overlapping.rectTransform;
        var pointer = new PointerEventData(EventSystem.current)
            { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)) };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        var top = hits.FirstOrDefault().gameObject;
        Check(top && top.transform.IsChildOf(menu.transform) && hits.Any(h => h.gameObject == overlapping.gameObject),
            $"{menu.name} receives the frontmost pointer hit over {overlapping.name} (front: {top?.name})");
    }
    private void CheckPartyControls(List<UpperButtonOption> choices, DialogBox box, NeuralNPC actor, Companion p)
    {
        if (!EventSystem.current) new GameObject("test-events", typeof(EventSystem));
        var initial = PartyRuntime.Ensure(Player.Instance);
        UnityEngine.Object.DestroyImmediate(initial);
        // A player tick restores its driver even if the earlier host was destroyed.
        AccessTools.Method(typeof(GameplayHost), "Postfix").Invoke(null, new object[] { Player.Instance });
        Check(Player.Instance.GetComponent<PartyRuntime>() && !initial, "Gameplay recreates the party UI driver after host destruction");
        box.isOpen = true;
        var sample = new Item("Travel coat", "ui_test_coat", "A mended travel coat.", 10, ItemCategory.Clothing, ItemSound.Cloth, 1f,
            new ItemComponent_Clothing(EquipmentSlotType.Chest, false, ItemComponent_Clothing.ClothingTier.Leather),
            new ItemComponent_Durability(100));
        sample.GetItemComponent<ItemComponent_Durability>().Durability = 72;
        var wallet = Player.Instance.worldInventory.inventory;
        wallet.TryAddItem(sample);
        var hidden = new Item("HIDDEN_Fur", "ui_test_fur", "", 0, ItemCategory.Clothing, ItemSound.Cloth, 0f);
        wallet.TryAddItem(hidden);
        var savedTrait = new PackEntry { Name = "HIDDEN_Fur" };
        p.Items.Add(savedTrait);
        var spare = new Item(sample.name, "ui_test_coat", "A spare coat.", 2, ItemCategory.Clothing, ItemSound.Cloth, 1f);
        var icon = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f));
        var iconProvider = new ItemComponent_Pickupable();
        Traverse.Create(iconProvider).Field("sprite").SetValue(icon);
        spare.AddItemComponent(iconProvider);
        wallet.TryAddItem(spare);
        choices.Single(c => c.label == "Gift an item").callback();
        var copies = GameObject.Find("Player pack").GetComponentsInChildren<Button>().Where(b => b.name == sample.name).ToArray();
        ClickPartyButton(copies[1]);
        Check(PaneContains("Item details", spare.GetFinalDescription()), "Gift selection distinguishes two physical coats with the same name");
        Check(GameObject.Find("Item artwork").GetComponentInChildren<Image>()?.sprite == icon &&
            !GameObject.Find("Item model"), "An item with only a provider sprite shows its own icon");
        Check(PartyButton("Give") && !GameObject.Find("Item details").GetComponentsInChildren<Button>().Any(b => b.name == "Lend"),
            "Gift-only inspection cannot lend items");
        ClickPartyButton("Back to packs");
        ClickPartyButton(copies[0]);
        Check(PaneContains("Item details", sample.GetFinalName()) && PaneContains("Item details", sample.GetFinalDescription()) &&
            PaneContains("Item details", $"Bulk  1     Value  {sample.GetFinalValue()} gold") && wallet.ContainsItem(spare) && wallet.ContainsItem(sample),
            "Gift inspection displays the selected coat's wear, armor, description and value without transferring it");
        var staleGift = PartyButton("Give");
        var otherPack = new Inventory { owner = actor.gameObject };
        Check(sample.TryMoveItemToInventory(otherPack), "Item moved to a third party while the gift panel was open");
        staleGift.onClick.Invoke();
        Check(otherPack.ContainsItem(sample) && !p.Pack.ContainsItem(sample) && !GameObject.Find("Item details"),
            "An old Give action cannot transfer an item from a different inventory");
        Check(sample.TryMoveItemToInventory(wallet), "Restored the coat to the player");
        spare.RemoveItemFromInventory();
        PartyUI.Refresh();
        Check(PaneContains("Player pack", sample.GetFinalName()), "External pack changes refresh the window");
        UnityEngine.Object.Destroy(icon);
        ClickPartyButton("Close");
        choices.Single(c => c.label == "Manage gear").callback();
        Check(PartyUI.Opened && PartyButton("Equipment") && Player.Instance.IsInputBlocked(), "Manage gear opens over the conversation and blocks player input");
        Check(PaneContains("Player pack", sample.GetFinalName()) && PaneContains("Follower pack", "Empty") &&
            !PaneContains("Player pack", "HIDDEN_Fur") && !PaneContains("Follower pack", "HIDDEN_Fur") &&
            !p.Accept(hidden, true) && wallet.ContainsItem(hidden), "Each pack shows its owner's items and protects hidden racial items");
        ClickPartyButton("Travel coat");
        ClickPartyButton("Lend");
        Check(!p.Accept(sample, false) && p.Items.Count(e => e.Item == sample) == 1, "An item already in the pack cannot be transferred twice");
        Check(!GameObject.Find("Item details"), "Transferring the inspected copy clears its old pack selection");
        Check(PaneContains("Follower pack", sample.GetFinalName() + " (loan)") && PaneContains("Player pack", "Empty"), "Lending moves the item between the two displayed packs");
        ClickPartyButton("Travel coat (loan)");
        Check(PaneContains("Item details", sample.GetFinalDescription()) && p.Pack.ContainsItem(sample) && p.Wears(EquipmentSlotType.Chest) == null,
            "Inspecting a loan from the follower pack preserves its ownership and equipment slot");
        ClickPartyButton("Equip");
        Check(p.ManagesOutfit && actor.isNude, "Previewing a garment preserves the actual unloaded outfit until confirmed");
        using (PartySkillApi.Register("checks.preview", (_, member) => new PartySkillBonuses { AttackDamage = member == actor ? 3 : 0 }))
            Check(GameObject.Find("Attack damage").GetComponentsInChildren<TextMeshProUGUI>().Count(t => t.text == "+3") == 2,
                "The current outfit and proposed outfit both show the custom follower's skill bonus");
        ClickPartyButton("Equip Travel coat");
        Check(p.Wears(EquipmentSlotType.Chest)?.Item == sample, "Gear panel lends and equips the exact item");
        ClickPartyButton("Travel coat (equipped)");
        ClickPartyButton("Reclaim");
        Check(actor.isNude && SceneText(actor).Contains(p.Name + " is nude."), "Reclaiming the last worn loan updates the speaker's appearance");
        Check(wallet.ContainsItem(sample) && p.Wears(EquipmentSlotType.Chest) == null && PaneContains("Player pack", sample.GetFinalName()), "Panel returns a reclaimed loan to the player's side");
        sample.RemoveItemFromInventory(); hidden.RemoveItemFromInventory(); p.Items.Remove(savedTrait); p.Pinned = false;
        var worn = Garment("Matching shirt", EquipmentSlotType.Chest);
        var extra = Garment("Matching shirt", EquipmentSlotType.Chest);
        wallet.TryAddItem(worn); wallet.TryAddItem(extra);
        Player.Instance.equippedItems[EquipmentSlotType.Chest] = worn;
        PartyUI.Refresh();
        ClickPartyButton("Matching shirt");
        ClickPartyButton("Lend");
        Check(p.Pack.ContainsItem(extra) && Player.Instance.equippedItems[EquipmentSlotType.Chest] == worn &&
            Player.Instance.IsItemEquipped(extra) == false, "Lending a matching spare leaves the original equipped");
        Player.Instance.equippedItems.Remove(EquipmentSlotType.Chest);
        worn.RemoveItemFromInventory(); p.Remove(p.Items.Single(e => e.Item == extra));
        ClickPartyButton("Equipment");
        Check(GameObject.Find("Companion Party UI").GetComponentsInChildren<TextMeshProUGUI>().Any(t => t.text.StartsWith("Chest ")),
            "Equipment tab displays the follower's equipment slots");
        ClickPartyButton("Orders");
        ClickPartyButton("Assist my target"); Check(p.Order == "Assist", "Order click changes the real follower's behavior");
        ClickPartyButton("Close"); Check(!PartyUI.Opened && box.isOpen, "Closing Manage gear returns to the conversation");
        box.isOpen = false;
        PartyUI.Refresh();
        ClickPartyButton(actor.GetFinalName());
        ClickPartyButton("Guard me"); Check(p.Order == "Guard", "Left health frame opens the follower's orders");
        Player.Instance.worldInventory.inventory.gold = 20;
        PartyButton("Give gold").GetComponentInParent<Canvas>().GetComponentInChildren<TMP_InputField>().SetTextWithoutNotify("7");
        ClickPartyButton("Give gold");
        Check(p.Gold == 7 && Player.Instance.worldInventory.inventory.gold == 13 && PartyUI.Opened, "Party controls transfer gold with the order window open");
        p.Gold = 0;
        ClickPartyButton("Close"); PartyUI.Refresh();
        ClickPartyButton("Party controls");
        Check(PartyUI.Opened && GameObject.Find("Companion Party UI").GetComponentsInChildren<Button>().Any(b => b.name.StartsWith(p.Name + " ")),
            "Party controls lists the recruited NPC");
        ClickPartyButton("NPC equipment in dialogue (on)");
        Plugin.EquipmentInDialogue.ConfigFile.Reload();
        Check(!Plugin.EquipmentInDialogue.Value, "The in-game equipment knowledge toggle persists after configuration reload");
        ClickPartyButton("NPC equipment in dialogue (off)");
        ClickPartyButton("Close");
        bool released = false;
        var tool = (Silverpine.ModdingTools.ModToolSession)Activator.CreateInstance(typeof(Silverpine.ModdingTools.ModToolSession),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            new object[] { "party-test", (Action)(() => released = true) }, null);
        PauseMenuManager.Instance.open = true;
        PartyUI.OpenRoster(tool); ClickPartyButton("Close");
        Check(released && tool.IsClosed, "Closing the roster releases the inventory Mods session");
        PauseMenuManager.Instance.open = false;
    }
    private System.Collections.IEnumerator CheckRotatingPreview(Item item)
    {
        float deadline = Time.realtimeSinceStartup + 8;
        var pane = GameObject.Find("Item details");
        while (!pane.GetComponentInChildren<RawImage>() && Time.realtimeSinceStartup < deadline) yield return null;
        var image = pane.GetComponentInChildren<RawImage>();
        var texture = image?.texture as RenderTexture;
        Check(texture && texture.IsCreated(), item.name + " renders to an independent model texture");
        var active = RenderTexture.active;
        RenderTexture.active = texture;
        var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
        pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
        RenderTexture.active = active;
        Check(pixels.GetPixels32().Any(pixel => pixel.a > 32), item.name + " has visible model pixels in the inspector");
        UnityEngine.Object.Destroy(pixels);
        var turntable = GameObject.Find("Party item preview stage").transform.Find("Turntable");
        var rotation = turntable.rotation;
        yield return new WaitForSecondsRealtime(.2f);
        Check(Quaternion.Angle(rotation, turntable.rotation) > 1 && item.inventory.ContainsItem(item),
            item.name + " rotates during conversation while staying in its original pack");
    }
    private static bool PaneContains(string pane, string label) =>
        GameObject.Find(pane).GetComponentsInChildren<TextMeshProUGUI>().Any(t => t.text == label);
    private void Awake()
    {
        if (!Application.isBatchMode || !File.Exists(Path.Combine(Paths.GameRootPath, "party-test-only"))) return;
        if (Environment.GetCommandLineArgs().Contains("-party-render-check"))
        {
            rendered = true;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += StartDisplayCheck;
            return;
        }
        string report = Path.Combine(Paths.GameRootPath, "party-checks.log");
        try
        {
            RunChecks();
            File.WriteAllLines(report + ".pending", passed.Concat(new[] { "PASS" }));
        }
        catch (Exception ex) { File.WriteAllLines(report + ".pending", passed.Concat(new[] { ex.ToString() })); }
        File.Move(report + ".pending", report);
        // The parent terminates only this disposable player after observing the report.
        System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
    }
    private void StartDisplayCheck(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= StartDisplayCheck;
        // Keep the actual scene's player, inventory and event system. No save is opened.
        var host = new GameObject("Party rendered checks").AddComponent<DisplayRunner>();
        host.StartCoroutine(RunDisplay());
    }
    private System.Collections.IEnumerator RunDisplay()
    {
        yield return null;
        yield return null;
        Exception failure = null;
        var sequence = DisplaySteps();
        while (true)
        {
            try { if (!sequence.MoveNext()) break; } catch (Exception ex) { failure = ex; break; }
            yield return sequence.Current;
        }
        string report = Path.Combine(Paths.GameRootPath, "party-checks.log");
        File.WriteAllLines(report + ".pending", passed.Concat(new[] { failure?.ToString() ?? "PASS" }));
        File.Move(report + ".pending", report);
    }
    private System.Collections.IEnumerator DisplaySteps()
    {
        var end = Time.realtimeSinceStartup + 30;
        while ((!Player.Instance || !MainMenuUI.Instance || !DialogBox.Instance || !ActionQueue.Instance || !EventSystem.current)
               && Time.realtimeSinceStartup < end) yield return null;
        Check(Player.Instance && MainMenuUI.Instance && DialogBox.Instance && EventSystem.current, "Native scene and UI event system loaded");
        MainMenuUI.Instance.Close();
        Check(Plugin.Ready, "Native player can display the party");
        var actor = NeuralNPC.neuralNPCs.Values.First(n => n && n.isActiveAndEnabled);
        var residents = NeuralNPC.neuralNPCs.Values.Where(n => n && !n.IsCustomNPC() && n.npcName != NPCName.None).ToArray();
        Check(residents.Select(n => n.npcName).Distinct().Count() == 10, "The live scene has the ten base-game residents");
        foreach (var resident in residents)
        {
            var owner = State.Get(resident);
            int count = owner.Items.Count;
            Check(owner.Covered == (BodyCoverage.Chest | BodyCoverage.Waist) &&
                owner.Worn.Any(e => !string.IsNullOrEmpty(e.Item.description) && e.Item.GetItemComponent<ItemComponent_SpecialVisibleClothing>() != null) &&
                State.Get(resident).Items.Count == count && !owner.Pinned &&
                owner.Items.All(e => e.Item.inventory == owner.Pack && resident.GetComponent<WorldInventory>()?.inventory != e.Item.inventory),
                resident.npcName + " starts with a described, equipped personal outfit exactly once");
        }
        CheckAldricOutfit(residents.Single(n => n.npcName == NPCName.Aldric));
        var archer = State.Get(residents.Single(n => n.npcName == NPCName.Orson));
        Check(archer.Items.Any(e => e.Item?.GetItemComponent<ItemComponent_RangedWeapon>() != null) &&
            archer.Items.Any(e => e.Name == "Quiver" && e.Item.GetItemComponent<ItemComponent_Charges>()?.HasCharge() == true),
            "Orson carries the native usable bow and a charged quiver in the personal pack");
        var p = State.Get(actor); p.Recruited = true; p.HP = p.LastMaxHP / 2;
        var player = Player.Instance;
        var old = PartyRuntime.Ensure(player);
        UnityEngine.Object.Destroy(old);
        yield return null;
        if (PauseMenuManager.Instance.open) PauseMenuManager.Instance.Close();
        end = Time.realtimeSinceStartup + 4;
        while (!GameObject.Find("Party HUD") && Time.realtimeSinceStartup < end) yield return null;
        yield return null;
        Check(!old && player.GetComponent<PartyRuntime>() && GameObject.Find("Party HUD"), "World updates restore the rendered party HUD");
        if (BlackScreen.Instance.IsActive())
        {
            CheckMenuOnTop(BlackScreen.Instance, PartyButton(p.Name).targetGraphic);
            yield return BlackScreen.Instance.FadeOutCoroutine(fadeAudio: false);
        }
        DebugUI.Instance.ShowDebugOptions();
        yield return null; yield return null;
        var hudGraphic = PartyButton(p.Name).targetGraphic;
        Check(hudGraphic.canvas.sortingOrder < GenericListUI.Instance.GetComponentInParent<Canvas>().sortingOrder,
            "The debug menu renders on a higher canvas than the party HUD");
        if (Chainloader.PluginInfos.ContainsKey("salt.silverpine.extradebug"))
            CheckMenuOnTop(GenericListUI.Instance, hudGraphic);
        GenericListUI.Instance.Close();
        yield return null;
        for (int i = 0; i < 10; i++) PartyUI.Refresh();
        var timer = new System.Diagnostics.Stopwatch();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        timer.Start();
        for (int i = 0; i < 500; i++) PartyUI.Refresh();
        timer.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        passed.Add($"HUD sample: 500 unchanged refreshes, {timer.Elapsed.TotalMilliseconds:0.###} ms, {allocated} managed bytes on the main thread");
        Check(PartyButton(p.Name).targetGraphic == hudGraphic, "An unchanged HUD keeps its original controls");
        Snapshot("hud", PartyButton(p.Name));
        ClickPartyButton(p.Name);
        yield return null; yield return null;
        Snapshot("orders", PartyButton("Orders"));
        TextInputUI.Instance.Open("Menu layer check", _ => true, _ => { });
        yield return null; yield return null;
        var field = TextInputUI.Instance.GetComponentInChildren<TMP_InputField>();
        var fieldRect = (RectTransform)field.transform;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position =
            RectTransformUtility.WorldToScreenPoint(null, fieldRect.TransformPoint(fieldRect.rect.center)) }, hits);
        Check(hits.First().gameObject.transform.IsChildOf(TextInputUI.Instance.transform) &&
            hits.Any(h => h.gameObject.transform.IsChildOf(GameObject.Find("Party window").transform)),
            "Native text entry draws and receives clicks above the open party controls, pointer hits " +
            string.Join(", ", hits.Take(7).Select(h => h.gameObject.name)));
        TextInputUI.Instance.Close();
        PartyUI.HandleEscape(true);
        Check(PartyUI.Opened, "Closing a foreground text menu with Escape keeps the underlying party window open");
        yield return null;
        ClickPartyButton("Equipment");
        yield return null; yield return null;
        Snapshot("equipment", PartyButton("Equipment"));
        ClickPartyButton("Close");
        var box = DialogBox.Instance; NeuralNPC.currentActiveDialogNeuralNPC = actor;
        box.DisplayText("Hello.", _ => { }, new List<UpperButtonOption>());
        end = Time.realtimeSinceStartup + 5;
        while (box.isAnimatingText && Time.realtimeSinceStartup < end) yield return null;
        var layout = Traverse.Create(box).Field("buttonOptionsLayoutGroup").GetValue<LayoutGroup>();
        Traverse.Create(box).Field("popOutButton").GetValue<Button>().onClick.Invoke();
        end = Time.realtimeSinceStartup + 5;
        while (!layout.GetComponent<CanvasGroup>().blocksRaycasts && Time.realtimeSinceStartup < end) yield return null;
        var gear = layout.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<TextMeshProUGUI>()?.text == "Manage gear");
        var wallet = player.worldInventory.inventory;
        var sword = ItemLibrary.GetItemByName("Iron Sword", true);
        wallet.TryAddItem(sword);
        wallet.items.Remove(sword); wallet.items.Insert(0, sword);
        bool loader = Chainloader.PluginInfos.ContainsKey(GearMods.Loader);
        var triangle = loader ? ItemLibrary.GetItemByName("Inspection Triangle", true) : null;
        if (triangle != null) { wallet.TryAddItem(triangle); wallet.items.Remove(triangle); wallet.items.Insert(1, triangle); }
        Check(gear.IsInteractable() && layout.GetComponent<CanvasGroup>().blocksRaycasts, "Manage gear is enabled in the open native conversation menu");
        ExecuteEvents.Execute(gear.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
        end = Time.realtimeSinceStartup + 5;
        while (!PartyUI.Opened && Time.realtimeSinceStartup < end) yield return null;
        Check(PartyUI.Opened, "Native conversation button and animation open the personal inventory");
        yield return null; yield return null;
        if (Probe)
        {
            Snapshot("inventory", PartyButton("Inventory"));
            ClickPartyButton("Sweetroll");
            yield return null; yield return null;
            Snapshot("food", PartyButton("Back to packs"));
            ClickPartyButton("Back to packs");
        }
        for (int i = 0; i < 20; i++) p.Items.Add(new PackEntry { Name = "Stored item " + i });
        p.Pack.UpdateEncumbered();
        PartyUI.Refresh();
        yield return null; yield return null;
        var left = GameObject.Find("Follower pack").GetComponentInChildren<ScrollRect>();
        var right = GameObject.Find("Player pack").GetComponentInChildren<ScrollRect>();
        var itemFace = PartyButton(sword.name);
        var prefab = Fields.Read<GameObject>(InventoryUI.Instance, "ItemFieldPrefab");
        Check(PartyLayout.Native && ((Image)itemFace.targetGraphic).sprite == prefab.GetComponent<Image>().sprite &&
            itemFace.GetComponentInChildren<TextMeshProUGUI>().font == prefab.GetComponentInChildren<TextMeshProUGUI>().font &&
            PaneContains("Player pack", sword.GetSuffixes(1)) && left.verticalScrollbar && right.verticalScrollbar,
            "Both packs use Silverpine's inventory artwork, font, weight and price formatting, and scrollbars");
        var l = new Vector3[4]; var r = new Vector3[4];
        left.viewport.GetWorldCorners(l); right.viewport.GetWorldCorners(r);
        Check(l[0].x >= 0 && l[2].x < r[0].x && r[2].x <= Screen.width && Mathf.Abs(l[2].y - r[2].y) < 1 &&
            Mathf.Abs(left.viewport.rect.width - right.viewport.rect.width) < 1, "Both pack columns fit side by side in the rendered game");
        float rightY = right.content.anchoredPosition.y;
        left.verticalNormalizedPosition = 0;
        Canvas.ForceUpdateCanvases();
        Check(left.content.anchoredPosition.y > 0 && Mathf.Abs(rightY - right.content.anchoredPosition.y) < 1, "Follower pack scrolls independently");
        float leftY = left.content.anchoredPosition.y;
        var spinner = SpinningItemManager.Instance;
        var priorTexture = Fields.Read<RenderTexture>(spinner, "currentRenderTexture");
        ClickPartyButton(sword.name);
        var inspection = CheckRotatingPreview(sword);
        while (inspection.MoveNext()) yield return inspection.Current;
        Check(!InventoryUI.Instance.open && Fields.Read<RenderTexture>(spinner, "currentRenderTexture") == priorTexture &&
            PaneContains("Item details", sword.GetFinalDescription()), "Conversation preview leaves the native inventory and its camera alone");
        var panel = (RectTransform)GameObject.Find("Party panel").transform;
        var normalSize = panel.sizeDelta;
        panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 760);
        PartyUI.Refresh(); Canvas.ForceUpdateCanvases();
        Check(!left.gameObject.activeInHierarchy && !right.gameObject.activeInHierarchy && PartyButton("Back to packs").IsActive(),
            "The narrow layout gives item details the pack area and keeps Back to packs accessible");
        ClickPartyButton("Back to packs");
        panel.sizeDelta = normalSize;
        yield return null; yield return null;
        if (triangle != null)
        {
            ClickPartyButton(triangle.name);
            inspection = CheckRotatingPreview(triangle);
            while (inspection.MoveNext()) yield return inspection.Current;
            ClickPartyButton("Back to packs");
        }
        yield return null; yield return null;
        Check(!GameObject.Find("Party item preview stage") && Mathf.Abs(left.content.anchoredPosition.y - leftY) < 1 &&
            Mathf.Abs(right.content.anchoredPosition.y - rightY) < 1, "Closing inspection releases the 3D stage and preserves both pack scroll positions");
        p.Gold++;
        PartyUI.Refresh();
        Check(left && left.isActiveAndEnabled && PaneContains("Follower pack", p.Gold + InventoryUI.GOLD_SPRITE),
            "A gold change updates the purse without rebuilding the list");
        p.Pack.UpdateEncumbered();
        PartyUI.Refresh();
        yield return null; yield return null;
        left = GameObject.Find("Follower pack").GetComponentInChildren<ScrollRect>();
        Check(Mathf.Abs(left.content.anchoredPosition.y - leftY) < 1,
            $"After an external inventory refresh the pack keeps its scroll position ({leftY} to {left.content.anchoredPosition.y})");
        p.Gold--;
        triangle?.RemoveItemFromInventory();
        sword.RemoveItemFromInventory();
        p.Items.RemoveAll(e => e.Name.StartsWith("Stored item "));
        var outfitCheck = CheckPortraits(actor, p, player, box);
        while (outfitCheck.MoveNext()) yield return outfitCheck.Current;
        ClickPartyButton("Orders");
        yield return null; yield return null;
        ClickPartyButton("Close");
        Check(box.isOpen && !PartyUI.Opened, "Rendered gear controls close back to the existing conversation");
        end = Time.realtimeSinceStartup + 5;
        while (!layout.enabled && Time.realtimeSinceStartup < end) yield return null;
        box.CloseBox();
        yield return null;
        Check(Silverpine.ModdingTools.InventoryModTools.TryOpen(Plugin.Id + ".controls") && PartyUI.Opened, "Installed Inventory Mods entry opens the roster");
        yield return null; yield return null;
        Snapshot("roster", PartyButton("Close"));
        DebugUI.Instance.ShowDebugOptions();
        yield return null; yield return null;
        var debugButton = GenericListUI.Instance.GetComponentsInChildren<Button>()
            .First(b => RectTransformUtility.RectangleContainsScreenPoint((RectTransform)GenericListUI.Instance.GetComponentInParent<Canvas>().transform,
                b.transform.TransformPoint(((RectTransform)b.transform).rect.center)));
        CheckMenuOnTop(GenericListUI.Instance, GameObject.Find("Party window").GetComponent<Image>(), (RectTransform)debugButton.transform);
        PartyUI.HandleEscape(true);
        Check(PartyUI.Opened, "The debug menu has keyboard priority over the Mods roster");
        GenericListUI.Instance.Close();
        yield return null;
        ClickPartyButton("Close");
        Check(PauseMenuManager.Instance.open && !PartyUI.Opened, "Rendered roster closes back to the inventory");
        PauseMenuManager.Instance.Close();
        var map = DungeonGenerationManager.Instance;
        var origin = map.currentPlayerWorldTilePosition;
        var destination = map.worldTiles.Keys.First(k => (k - origin).sqrMagnitude == 1 && !map.worldTiles[k].IsDungeonInstance());
        var followers = NeuralNPC.neuralNPCs.Values.Where(n => n && n != actor && n.isActiveAndEnabled && !n.sleeping &&
            map.GetPositionWorldTile(n.transform.GetVector2IntPosition()) == map.worldTiles[origin]).Take(2).Select(n => State.Get(n)).ToArray();
        Check(followers.Length == 2 && !actor.sleeping, "World has standing and downed travel fixtures");
        foreach (var f in followers) f.Recruited = true;
        followers[1].DownSince = Combat.Turn;
        var downedPos = followers[1].Actor.transform.position;
        int departureTurn = Combat.Turn;
        map.EnterWorldTile(destination, map.GetTravelTargetPosition(destination));
        var arrival = player.transform.GetVector2IntPosition();
        var guardPos = actor.transform.GetVector2IntPosition();
        var otherPos = followers[0].Actor.transform.GetVector2IntPosition();
        Check(map.GetPositionWorldTile(arrival) == map.worldTiles[destination] && departureTurn == Combat.Turn &&
            guardPos != arrival && otherPos != arrival && guardPos != otherPos &&
            (guardPos - arrival).sqrMagnitude <= 9 && (otherPos - arrival).sqrMagnitude <= 9 &&
            followers[1].Actor.transform.position == downedPos, "Two followers arrive on distinct tiles in the same crossing while a downed member stays behind");
        foreach (var f in followers) f.Recruited = false;

        var enemyPos = new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right }
            .Select(d => guardPos + d).Where(v => !TurfCollider.HasImpassableCollider(v)).OrderByDescending(v => (v - arrival).sqrMagnitude).First();
        var attacker = TestEnemy(enemyPos);
        var decoy = TestEnemy(guardPos);
        attacker.gameObject.AddComponent<NPCVisibleObject>().description = "a grey wolf";
        decoy.gameObject.AddComponent<NPCVisibleObject>().description = "a marsh rat";
        var attack = new Ability_BasicAttack(0, 3, 3, "", DamageType.Normal);
        Traverse.Create(attacker).Field("abilities").SetValue(new List<Ability> { attack });
        p.Order = "Guard"; p.HP = p.LastMaxHP;
        var weapon = new Item("Test weapon", "", "", 1, ItemCategory.Weapon, ItemSound.None, 0f, new ItemComponent_MeleeWeapon(8, 8, 0, 0, 5));
        player.worldInventory.inventory.TryAddItem(weapon);
        Check(p.Accept(weapon, true) && p.Equip(p.Items.Single(e => e.Item == weapon), true), "Guard equipped for the retaliation check");
        var queue = Traverse.Create(ActionQueue.Instance).Field("queueActions").GetValue<List<QueueAction>>();
        Combat.Focus(decoy.GetComponent<Damagable>());
        Check(SceneText(actor).Contains("currently out of combat"), "Nearby enemies and a player target alone do not put the speaker in combat");
        AccessTools.Method(typeof(Enemy), "OnPreProcessTurn").Invoke(attacker, null);
        var strike = queue.Last(q => q.queuer == attacker.gameObject && q.priority == ActionQueuePriority.Attack);
        queue.Remove(strike); strike.action();
        Check(p.Attacker == attacker && Combat.Target(p) == attacker, "Guard prioritizes the enemy that actually struck them over the player's target");
        Check(SceneText(actor).Contains("under attack from a grey wolf"), "Dialogue identifies the follower's actual attacker");
        p.Order = "Assist";
        Check(Combat.Target(p) == decoy, "Assist follows the player's target even when someone else hit the follower");
        p.Order = "Guard";
        var attackPerk = PartySkillApi.Register("checks.attack", (leader, member) =>
            new PartySkillBonuses { AttackDamage = leader == player && member == actor ? 7 : 0 });
        AccessTools.Method(typeof(PathfindingEntity), "OnPreProcessTurn").Invoke(actor.GetComponent<PathfindingEntity>(), null);
        var counter = queue.Last(q => q.queuer == actor.gameObject && q.longAction != null);
        queue.Remove(counter);
        var prompt = actor.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!prompt.IsCompleted) yield return null;
        string text = prompt.GetAwaiter().GetResult();
        Check(text.Contains(p.Name + " is lightly wounded.") && text.Contains("fighting a grey wolf") &&
            text.Contains("personal belongings") && !text.Contains("fighting a marsh rat"),
            "The game's assembled dialogue prompt names the speaker's wound and actual opponent alongside the pack");
        Check(text.Contains(p.Name + " wields Test weapon."), "The speaking NPC's assembled prompt identifies their equipped weapon");
        var victim = attacker.GetComponent<Damagable>();
        int hp = victim.HP;
        while (counter.longAction.MoveNext()) yield return counter.longAction.Current;
        Check(hp - victim.HP == 15 && decoy.GetComponent<Damagable>().HP == decoy.GetComponent<Damagable>().MaxHP,
            "The guard's eight-damage weapon and seven-point skill bonus deal fifteen damage to the attacker");
        attackPerk.Dispose();
        // The live scene keeps moving during the damage animation. Provide a living
        // target in reach for the separate check of target selection after a kill.
        decoy.transform.position = actor.transform.position;
        Combat.Focus(decoy.GetComponent<Damagable>());
        Combat.RememberAttack(p, attacker);
        victim.HP = 0;
        string afterFight = SceneText(actor);
        Check(!afterFight.Contains("grey wolf") && afterFight.Contains(p.Name + " is "),
            "The next prompt drops the defeated wolf");
        Check(Combat.Target(p) == decoy && !p.Attacker, "Guard returns to the player's living target once the attacker is defeated");
        UnityEngine.Object.DestroyImmediate(attacker.gameObject);
        UnityEngine.Object.DestroyImmediate(decoy.gameObject);
        Combat.ApplyDamage(p, p.LastMaxHP * 100, DamageType.True);
        var downPrompt = actor.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!downPrompt.IsCompleted) yield return null;
        Check(downPrompt.GetAwaiter().GetResult().Contains(p.Name + " is alive and incapacitated."),
            "The assembled prompt says the downed speaker is alive and cannot stand");
        Supplies.Revive(p, helpedByPlayer: true);
        var upPrompt = actor.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!upPrompt.IsCompleted) yield return null;
        string afterHelp = upPrompt.GetAwaiter().GetResult();
        Check(afterHelp.Contains("The player recently helped them back to their feet.") && !afterHelp.Contains(p.Name + " is alive and incapacitated."),
            "A fresh assembled prompt replaces incapacitation with the player's help");
        var journal = new Item("Private field journal", "", "", 1, ItemCategory.Miscellaneous, ItemSound.None, 0f);
        player.worldInventory.inventory.TryAddItem(journal);
        Check(p.Accept(journal, false), "The wearer has a private carried item");
        var witness = followers[0].Actor;
        witness.GetComponent<EntityMover>().Teleport(actor.transform.GetVector2IntPosition());
        var seen = witness.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!seen.IsCompleted) yield return null;
        string observed = seen.GetAwaiter().GetResult();
        Check(observed.IndexOf(p.Name + " is nude", StringComparison.OrdinalIgnoreCase) >= 0,
            "Visible NPCs observe the wearer's current coverage");
        Check(observed.IndexOf(p.Name + " wields Test weapon", StringComparison.OrdinalIgnoreCase) >= 0 &&
            !observed.Contains(journal.name), "A nearby speaker sees the named wearer's weapon and cannot see inside their pack");
        var priorGroup = NeuralNPC.multiDialogParticipants;
        var effects = actor.GetComponent<StatusEffectsTarget>() ?? actor.gameObject.AddComponent<StatusEffectsTarget>();
        var npcAllure = new StatusEffect_Irresistible();
        var playerAllure = new StatusEffect_Irresistible();
        try
        {
            NeuralNPC.multiDialogParticipants = new List<NeuralNPC> { actor, witness };
            string baseline = SceneText(witness);
            effects.AddStatusEffect(npcAllure, 4, quiet: true);
            var groupPrompt = witness.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
            while (!groupPrompt.IsCompleted) yield return null;
            string groupText = groupPrompt.GetAwaiter().GetResult();
            int groupStart = groupText.IndexOf("People " + witness.GetFinalName() + " can see in this conversation", StringComparison.Ordinal);
            Check(groupStart >= 0 && groupText.Substring(groupStart).Contains(p.Name + " wields Test weapon.") &&
                !groupText.Contains(journal.name), "The native group reply prompt foregrounds the other speaker's live appearance and keeps their pack private");
            string npcPull = $"For some reason, {witness.GetFinalName()} finds {p.Name} irresistible.";
            string playerPull = $"For some reason, {witness.GetFinalName()} finds {player.playerName} irresistible.";
            string withAllure = SceneText(witness);
            Check(groupText.Contains(npcPull) && !groupText.Contains(playerPull) && npcAllure.remainingTurns == 4 &&
                withAllure.IndexOf(npcPull, StringComparison.Ordinal) == withAllure.LastIndexOf(npcPull, StringComparison.Ordinal) &&
                withAllure.Replace("\n" + npcPull, "") == baseline,
                "NPC Allure adds exactly the base game's attraction sentence to the group prompt");
            Check(!SceneText(actor).Contains(p.Name + " finds " + p.Name + " irresistible."),
                "Switching to the Allure wearer never makes them react to themselves");
            var shirt = Garment("Cobalt travelling shirt", EquipmentSlotType.Chest);
            player.worldInventory.inventory.TryAddItem(shirt);
            Check(p.Accept(shirt, false) && p.Equip(p.Items.Single(e => e.Item == shirt), true) &&
                SceneText(witness).Split('\n').Any(line => line.StartsWith("- " + p.Name + " ", StringComparison.Ordinal) && line.Contains(shirt.name)),
                "A newly equipped garment appears in the group's next prompt");
            p.Remove(p.Items.Single(e => e.Item == shirt));
            Check(!SceneText(witness).Contains(shirt.name), "Removing a garment clears it from the next group appearance");
            Plugin.EquipmentInDialogue.Value = false;
            player.statusEffectsTarget.AddStatusEffect(playerAllure, 4, quiet: true);
            var toggled = witness.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
            while (!toggled.IsCompleted) yield return null;
            string both = toggled.GetAwaiter().GetResult();
            Check(both.IndexOf(weapon.name, StringComparison.OrdinalIgnoreCase) < 0,
                "Disabling NPC equipment omits the weapon from both group and nearby observations");
            Check(both.Contains(npcPull) && both.Contains(playerPull), "Simultaneous NPC and player Allure retain their own named reactions with gear knowledge off");
            effects.ReduceRemainingTurns(npcAllure, 4);
            var expired = witness.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
            while (!expired.IsCompleted) yield return null;
            string playerOnly = expired.GetAwaiter().GetResult();
            Check(!playerOnly.Contains(npcPull) && playerOnly.Contains(playerPull),
                "When NPC Allure expires the next reply only has the player's native Allure reaction");
        }
        finally
        {
            effects.RemoveStatusEffect(npcAllure);
            player.statusEffectsTarget.RemoveStatusEffect(playerAllure);
            NeuralNPC.multiDialogParticipants = priorGroup;
            Plugin.EquipmentInDialogue.Value = true;
        }
        var far = followers[1].Actor.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!far.IsCompleted) yield return null;
        Check(far.GetAwaiter().GetResult().IndexOf(weapon.name, StringComparison.OrdinalIgnoreCase) < 0, "An out-of-sight NPC receives no equipment observation");
        Plugin.EquipmentInDialogue.Value = false;
        var ownHidden = actor.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!ownHidden.IsCompleted) yield return null;
        string privatePrompt = ownHidden.GetAwaiter().GetResult();
        Check(!privatePrompt.Contains(p.Name + " is nude.") && !privatePrompt.Contains(p.Name + " is currently naked."),
            "Disabled gear knowledge omits both companion and native exposure text from the speaker's assembled prompt");
        var hidden = witness.GetCombinedPrompt(new List<NeuralNPC.DialogElement>(), false);
        while (!hidden.IsCompleted) yield return null;
        string unseen = hidden.GetAwaiter().GetResult();
        Check(unseen.IndexOf(weapon.name, StringComparison.OrdinalIgnoreCase) < 0 &&
            unseen.IndexOf(p.Name + " is nude", StringComparison.OrdinalIgnoreCase) < 0 &&
            !SceneText(actor).Contains(weapon.name) && SceneText(actor).Contains(journal.name) && p.Wears(EquipmentSlotType.Weapon).Item == weapon,
            "Turning off gear knowledge removes worn items from both perspectives and preserves the real loadout and private pack");
        Plugin.EquipmentInDialogue.Value = true;
        var back = origin - destination;
        var direction = new[] { Direction.Up, Direction.Down, Direction.Left, Direction.Right }
            .Single(d => Vector2Int.zero.GetDirectionPosition(d) == back);
        // The player bumps the border from one tile inside its row of changers.
        var edge = map.GetTravelTargetPosition(destination) + back * (back.x < 0 || back.y < 0 ? 49 : 48);
        player.Teleport(edge);
        map.ChangeWorldTile(direction);
        var homeArrival = player.transform.GetVector2IntPosition();
        var homeGuard = actor.transform.GetVector2IntPosition();
        Check(map.currentPlayerWorldTilePosition == origin && map.GetPositionWorldTile(homeArrival) == map.worldTiles[origin] &&
            homeGuard != homeArrival && (homeArrival - homeGuard).sqrMagnitude <= 9 &&
            map.GetPositionWorldTile(homeGuard) == map.worldTiles[origin], "An ordinary border crossing brings the follower through on the arrival side");
        CheckPartySkills(actor, followers[0].Actor);
        var crossing = CheckMovingCustomFollower(map, origin, destination);
        while (crossing.MoveNext()) yield return crossing.Current;
    }

    private System.Collections.IEnumerator CheckMovingCustomFollower(DungeonGenerationManager map, Vector2Int origin, Vector2Int away)
    {
        var east = origin + Vector2Int.right;
        if (map.worldTiles.TryGetValue(east, out var tile) && !tile.IsDungeonInstance()) away = east;
        map.EnterWorldTile(away, map.GetTravelTargetPosition(away));
        var spot = map.GetTravelTargetPosition(away) + new Vector2Int(-48, 47);
        var prefab = SerializationManager.GetPrefabFromName("prefab_npc_custom");
        var instance = UnityEngine.Object.Instantiate(prefab, spot.ToVector3(prefab.transform.position.z), prefab.transform.rotation);
        var npc = instance.GetComponent<NeuralNPC>();
        var handler = instance.GetComponent<CustomNPCHandler>();
        npc.npcName = handler.slot = NPCName.CustomNPCSlot1;
        handler.customContentName = "Crossing fixture";
        NeuralNPC.neuralNPCs.Add(npc.npcName, npc);
        var routine = instance.GetComponent<NPCRoutineExecutor>();
        routine.currentRoutine = new NPCRoutine("waiting", "waiting", "waiting", spot) { executor = routine };
        yield return null;
        Check(PartyApi.Recruit(npc), "The custom NPC prefab joins the party before travelling");
        var mover = npc.GetComponent<EntityMover>();
        var actions = Fields.Read<List<QueueAction>>(ActionQueue.Instance, "queueActions");
        var direction = new[] { Direction.Up, Direction.Down, Direction.Right, Direction.Left }
            .First(d => !TurfCollider.HasImpassableCollider(spot.GetDirectionPosition(d)));
        var next = spot.GetDirectionPosition(direction);
        TravelStepWitness NewWitness()
        {
            var go = new GameObject("Travel step witness");
            go.transform.position = next.ToVector3(0);
            go.AddComponent<TurfRegistrar>().Register();
            return go.AddComponent<TravelStepWitness>();
        }
        var unloaded = NewWitness();
        var surviving = NewWitness();
        Check(mover.TryMove(direction), "Native movement queues a step with two terrain callbacks");
        var step = actions.Single(a => a.queuer == instance && a.priority == ActionQueuePriority.Movement);
        actions.Remove(step);
        step.beforeCallback();
        Check(mover.moving && !Turfs.GetTurfGameObjects(spot).Contains(instance), $"Silverpine removes a walking follower from its departure tile {spot}");
        string failure = null;
        int journeys = 0;
        void CountArrivals(Player player, PartyActivity activity, IReadOnlyList<NeuralNPC> members)
        {
            if (activity == PartyActivity.TravelledTogether && members.Contains(npc)) journeys++;
        }
        void Capture(string message, string trace, LogType type)
        {
            if (message.StartsWith("Failed to unregister " + instance.name)) failure = message;
        }
        Application.logMessageReceived += Capture;
        PartySkillApi.PlayerActivity += CountArrivals;
        try
        {
            int departureTurn = Combat.Turn;
            map.EnterWorldTile(origin, map.GetTravelTargetPosition(origin));
            Check(failure == null && npc.transform.GetVector2IntPosition() == spot,
                "Crossing waits for the native step before trying to remove the NPC again. " + failure);
            UnityEngine.Object.DestroyImmediate(unloaded.gameObject);
            yield return step.longAction;
            step.afterCallback();
            Check(!mover.moving && surviving.Calls == 1, "The queued step finishes and calls its surviving terrain handler once");
            float deadline = Time.realtimeSinceStartup + 3;
            while (map.GetPositionWorldTile(npc.transform.GetVector2IntPosition()) != map.worldTiles[origin] &&
                Time.realtimeSinceStartup < deadline) yield return null;
            var landed = npc.transform.GetVector2IntPosition();
            var playerPos = Player.Instance.transform.GetVector2IntPosition();
            Check(failure == null && Combat.Turn == departureTurn && landed != playerPos && (landed - playerPos).sqrMagnitude <= 9 &&
                Turfs.GetTurfGameObjects(landed).Count(g => g == instance) == 1 &&
                !Turfs.GetTurfGameObjects(next).Contains(instance) && journeys == 1,
                "A custom follower finishes its step and arrives registered exactly once without another player turn");
        }
        finally
        {
            Application.logMessageReceived -= Capture;
            PartySkillApi.PlayerActivity -= CountArrivals;
            if (surviving) UnityEngine.Object.Destroy(surviving.gameObject);
        }
    }
    private void CheckPartySkills(NeuralNPC actor, NeuralNPC other)
    {
        var p = State.Get(actor);
        var baseline = Stats.Read(p);
        var otherMember = State.Get(other);
        int otherBaseHealth = otherMember.LastMaxHP;
        var queried = new HashSet<NeuralNPC>();
        int rank = 1, hp = p.HP;
        using var leadership = PartySkillApi.Register("checks.leadership", (player, member) =>
        {
            queried.Add(member);
            if (player != Player.Instance || member != actor) return default;
            return new PartySkillBonuses { MaxHealth = rank * 10, MaxEnergy = 5, CarryCapacity = rank * 3,
                NormalArmor = 10, FireArmor = 2, FrostArmor = 3, HealthRegenerationPerTurn = 2,
                PotionPotencyBonus = .5f, MeleeCriticalChance = .1f, MeleeParryChance = .2f,
                DurabilityPreservationChance = .3f, ExtraStepChance = .4f };
        });
        using var support = PartySkillApi.Register("checks.support", (_, _) => new PartySkillBonuses { MaxHealth = 4, CarryCapacity = 1 });
        using var failing = PartySkillApi.Register("checks.failure", (_, _) => throw new InvalidOperationException("fixture provider"));
        var stats = Stats.Read(p);
        Check(queried.SetEquals(new[] { actor }) && p.HP == hp && p.LastMaxHP == baseline.MaxHP + 14 &&
            p.Pack.maxBulk == baseline.Capacity + 4 && stats.MaxEnergy == baseline.MaxEnergy + 5 &&
            otherMember.LastMaxHP == otherBaseHealth, "Skill providers stack on a recruited NPC and receive only party members");
        Check(PartyApi.Recruit(other) && queried.Contains(other) && otherMember.LastMaxHP == otherBaseHealth + 4 &&
            p.LastMaxHP == baseline.MaxHP + 14, "A second recruit gets the shared perk and only their own qualifying bonuses");
        PartyApi.Dismiss(other);
        Check(stats.Armor[(int)DamageType.Fire] == baseline.Armor[(int)DamageType.Fire] + 2 &&
            stats.Armor[(int)DamageType.Frost] == baseline.Armor[(int)DamageType.Frost] + 3 &&
            Mathf.Approximately(stats.Potency, baseline.Potency + .5f) && Mathf.Approximately(stats.Crit, baseline.Crit + .1f) &&
            Mathf.Approximately(stats.Parry, baseline.Parry + .2f) && Mathf.Approximately(stats.Speed, baseline.Speed + .4f) &&
            Mathf.Approximately(stats.Preserve, baseline.Preserve + .3f), "Skill effects use the same effective stats as racial traits and worn equipment");
        p.HP = stats.MaxHP;
        Check(Combat.ApplyDamage(p, 16, DamageType.Normal) == Mathf.CeilToInt(16 * Mathf.Pow(.5f, (baseline.Armor[0] + 10) / 10f)),
            "Skill armor mitigates a live hit");
        int wounded = p.HP;
        Supplies.Tick(p);
        Check(p.HP == wounded + 2, "Skill regeneration restores HP on the normal supply turn");
        rank = 2;
        PartySkillApi.Refresh();
        Check(p.LastMaxHP == baseline.MaxHP + 24 && p.Pack.maxBulk == baseline.Capacity + 7, "A skill rank change refreshes active limits in the same turn");
        State.Restore(State.Capture());
        p = State.Get(actor);
        Check(p.LastMaxHP == baseline.MaxHP + 24 && p.Pack.maxBulk == baseline.Capacity + 7, "Loading a save resolves the current skills exactly once");
        p.HP = p.LastMaxHP;
        p.Energy = Stats.Read(p).MaxEnergy;
        PartyApi.Dismiss(actor);
        queried.Clear();
        PartySkillApi.Refresh();
        Check(queried.Count == 0 && p.HP == baseline.MaxHP && p.Energy == baseline.MaxEnergy && p.Pack.maxBulk == baseline.Capacity,
            "Dismissal removes the skills and clamps HP, energy and capacity immediately");
        Check(PartyApi.Recruit(actor) && p.LastMaxHP == baseline.MaxHP + 24, "Recruiting again restores the current skill ranks");
        leadership.Dispose();
        leadership.Dispose();
        Check(p.LastMaxHP == baseline.MaxHP + 4 && p.Pack.maxBulk == baseline.Capacity + 1, "Disposing one skill provider preserves other providers' benefits");
        p.HP = 0; p.DownSince = Combat.Turn;
        support.Dispose();
        Check(p.Down && p.HP == 0 && p.LastMaxHP == baseline.MaxHP, "Removing the last bonus preserves incapacitation and restores baseline stats");
    }
    private void CheckAldricOutfit(NeuralNPC aldric)
    {
        var trader = State.Get(aldric);
        Check(aldric.GetComponent<Vendor>() && string.Equals(aldric.occupation, "trader", StringComparison.OrdinalIgnoreCase) &&
            trader.Items.Count == 2 && trader.Wears(EquipmentSlotType.Chest)?.Name == "Merchant's Green Vest" &&
            trader.Wears(EquipmentSlotType.Legs)?.Name == "Merchant's Breeches",
            $"Aldric's native occupation is '{aldric.occupation}' and his starter kit contains only the two merchant garments");

        string original = State.Capture();
        var vest = trader.Wears(EquipmentSlotType.Chest);
        var breeches = trader.Wears(EquipmentSlotType.Legs);
        vest.Name = vest.Item.name = "Smith's Green Work Vest";
        vest.Item.GetItemComponent<ItemComponent_Durability>().Durability = 37;
        breeches.Name = breeches.Item.name = "Smith's Work Breeches";
        breeches.Slot = 0;
        var hammer = ItemLibrary.GetItemByName("Hammer", true);
        trader.Pack.TryAddItem(hammer);
        trader.Items.Add(new PackEntry { Name = hammer.name, Sprite = hammer.spriteName, Item = hammer });
        State.Restore(State.Capture());
        trader = State.Get(aldric);
        vest = trader.Wears(EquipmentSlotType.Chest);
        Check(vest?.Item.name == "Merchant's Green Vest" && vest.Name == vest.Item.name &&
            vest.Item.GetItemComponent<ItemComponent_Durability>().Durability == 37 &&
            trader.Items.Any(e => e.Slot == 0 && e.Item.name == "Merchant's Breeches") &&
            trader.Items.Single(e => e.Name == "Hammer").Item.inventory == trader.Pack && trader.Items.Count == 3,
            "A version 0.2.3 outfit updates in place and preserves its wear, unequipped breeches, and existing hammer");
        State.Restore(original);
    }

    private static TaskCompletionSource<string> clothingReply;
    private static int clothingRequests;
    private static bool AnswerClothingQuestion(NeuralNPC __instance, string question, ref Task<string> __result)
    {
        if (!question.StartsWith("Should " + __instance.GetFinalName() + " still be naked in this new scene?", StringComparison.Ordinal))
            return true;
        clothingRequests++;
        __result = clothingReply.Task;
        return false;
    }

    private System.Collections.IEnumerator CheckPortraits(NeuralNPC actor, Companion p, Player player, DialogBox box)
    {
        var fields = Traverse.Create(actor);
        var oldPortrait = fields.Field("dialogSprite").GetValue<Sprite>();
        var oldAlternate = actor.dialogNudeSprite;
        var oldExpression = fields.Field("currentExpression").GetValue<Sprite>();
        var regular = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.zero);
        var alternate = Sprite.Create(Texture2D.blackTexture, new Rect(0, 0, 1, 1), Vector2.zero);
        fields.Field("dialogSprite").SetValue(regular);
        fields.Field("currentExpression").SetValue(null);
        actor.dialogNudeSprite = alternate;
        var mover = actor.GetComponent<EntityMover>();
        var mapOriginal = mover.nonDirectionalSprite;
        string name = actor.GetFinalName();
        CustomContentDefinition_NPC.loaded.TryGetValue(name, out var oldDef);
        const string art = "Companion Party QA artwork";
        CustomContentDefinition_NPC.loaded[name] = new CustomContentDefinition_NPC { enabled = true, overrideExisting = true, customPlayerCharacterDefinitionName = art };
        CustomContentDefinition_PlayerCharacter.loaded[art] = new CustomContentDefinition_PlayerCharacter { smallNudeSprites = { [actor.sex] = alternate } };
        actor.DoStartNPCMode(DialogBox.SpriteSwitchMode.Instant);
        foreach (var entry in p.Worn.ToArray()) entry.Slot = 0;
        p.Clamp();
        for (int i = 0; i < 5; i++) yield return null;
        var image = Traverse.Create(box).Field("npcImage").GetValue<Image>();
        Check(box.isOpen && actor.GetDialogSprite() == alternate && image.sprite == alternate &&
            mover.nonDirectionalSprite == alternate && actor.gameObject.GetSpriteRendererExtended().sprite == alternate,
            "Removing the last body garment updates the open portrait and linked playerSILC map art");
        var coat = Garment("Portrait check coat", EquipmentSlotType.Chest);
        player.worldInventory.inventory.TryAddItem(coat);
        Check(p.Accept(coat, true) && p.Equip(p.Items.Last(), true), "Outfit change reaches the normal companion equip path");
        for (int i = 0; i < 5; i++) yield return null;
        Check(image.sprite == regular && mover.nonDirectionalSprite == mapOriginal && SceneText(actor).Contains("uncovered below the waist"),
            "Re-equipping a shirt restores the normal portrait and map art and reports partial coverage");
        var entryCoat = p.Items.Last();
        var select = AccessTools.Method(typeof(NeuralNPC), "GetActiveNPCFunctions");
        NPCFunction Clothing(string line, bool tools) => ((List<NPCFunction>)select.Invoke(actor, new object[] { line, tools }))
            .OfType<NPCFunction_ChangeClothingState>().Single();
        var undress = Clothing(name + " removes a coat.", false);
        Check(undress.APIName == "change_clothing_state_to_nude" && Clothing("", true).APIName == undress.APIName,
            "Both native dialogue paths select the NPC's undress action");
        undress.Invoke().GetAwaiter().GetResult();
        undress.Invoke().GetAwaiter().GetResult();
        for (int i = 0; i < 5; i++) yield return null;
        Check(entryCoat.Slot == 0 && entryCoat.RedressSlot == (int)EquipmentSlotType.Chest && image.sprite == alternate &&
            SceneText(actor).Contains("is nude") && actor.AskYesNoCotQuestion("Should " + name + " still be naked in this new scene?", -1).Result,
            "Confirmed dialogue undress updates the real pack, open portrait and scene, and repeating it is harmless");
        var knowledge = Plugin.EquipmentInDialogue.Value;
        Plugin.EquipmentInDialogue.Value = false;
        try
        {
            var redress = Clothing("", true);
            Check(redress.APIName == "change_clothing_state_to_clothed" && Clothing(name + " puts it back on.", false).Name == redress.Name &&
                undress.Name != redress.Name, "Consecutive turns have distinct actions even with equipment descriptions disabled");
            redress.Invoke().GetAwaiter().GetResult();
            redress.Invoke().GetAwaiter().GetResult();
        }
        finally { Plugin.EquipmentInDialogue.Value = knowledge; }
        for (int i = 0; i < 5; i++) yield return null;
        Check(p.Wears(EquipmentSlotType.Chest) == entryCoat && entryCoat.Item == coat && entryCoat.Loan &&
            image.sprite == regular && mover.nonDirectionalSprite == mapOriginal, "Dialogue redress restores the same loan and both portraits");
        var answers = new Harmony("silverpine.companionparty.checks.scene-answers");
        var ask = AccessTools.Method(typeof(NeuralNPC), nameof(NeuralNPC.AskQuestion));
        answers.Patch(ask, prefix: new HarmonyMethod(typeof(Checks), nameof(AnswerClothingQuestion)));
        string question = "Should " + name + " still be naked in this new scene?";
        try
        {
            PartyApi.Dismiss(actor);
            actor.dialogNudeSprite = null;
            var residentAction = new NPCFunction_ChangeClothingState { owner = actor };
            Check(!residentAction.IsActive("undresses") && !residentAction.IsAPIActive(),
                "A dismissed resident without alternate art uses Silverpine's normal clothing eligibility");
            actor.dialogNudeSprite = alternate;
            var native = Clothing(name + " undresses.", false);
            Check(!p.Recruited && native.GetType() == typeof(NPCFunction_ChangeClothingState) && !native.IsAPIActive(),
                "Dismissal immediately restores the base game's clothing action and tool eligibility");
            var change = native.Invoke();
            while (!change.IsCompleted) yield return null;
            change.GetAwaiter().GetResult();
            Check(actor.isNude && entryCoat.Slot == 0 && entryCoat.RedressSlot == (int)EquipmentSlotType.Chest &&
                native.IsAPIActive(), "A native undress action stows the resident's actual coat and enables native redress");
            foreach (bool stayNude in new[] { true, false })
            {
                actor.isNude = false; // Both native dialogue entry points clear the flag while asking.
                clothingReply = new TaskCompletionSource<string>();
                var pending = actor.AskYesNoCotQuestion(question, -1);
                Check(!pending.IsCompleted && !SceneText(actor).Contains(name + " is nude."),
                    "The resident's new scene waits for the native model without supplying a nude verdict");
                clothingReply.SetResult(stayNude ? "Yes" : "No");
                while (!pending.IsCompleted) yield return null;
                actor.isNude = pending.GetAwaiter().GetResult();
                Check(actor.isNude == stayNude && (p.Wears(EquipmentSlotType.Chest) == entryCoat) == !stayNude &&
                    actor.GetDialogSprite() == (stayNude ? alternate : regular) &&
                    mover.nonDirectionalSprite == (stayNude ? alternate : mapOriginal), "The native scene answer matches the real pack and artwork: " + stayNude);
            }
            Check(clothingRequests == 2 && entryCoat.Item == coat && entryCoat.Loan, "Two resident scene checks use two native requests and restore the original loan");
            clothingReply = new TaskCompletionSource<string>();
            var beforeRecruitment = actor.AskYesNoCotQuestion(question, -1);
            Check(PartyApi.Recruit(actor), "The resident rejoins during a pending scene answer");
            clothingReply.SetResult("Yes");
            while (!beforeRecruitment.IsCompleted) yield return null;
            Check(!beforeRecruitment.Result && p.Wears(EquipmentSlotType.Chest) == entryCoat &&
                !actor.AskYesNoCotQuestion(question, -1).Result && clothingRequests == 3,
                "Recruitment keeps the equipped coat and subsequent party checks bypass the model");
        }
        finally { answers.Unpatch(ask, HarmonyPatchType.Prefix, answers.Id); }
        actor.dialogNudeSprite = null;
        Clothing(name + " undresses.", false).Invoke().GetAwaiter().GetResult();
        Check(actor.GetDialogSprite() == regular, "An NPC without alternate artwork retains the regular portrait while nude");
        Check(actor.isNude && entryCoat.Slot == 0, "An NPC without alternate artwork can still undress");
        p.Remove(entryCoat);
        Check(!new NPCFunction_ChangeClothingState { owner = actor }.IsAPIActive(), "Reclaiming the only loan leaves no outfit to recreate");
        if (oldDef == null) CustomContentDefinition_NPC.loaded.Remove(name); else CustomContentDefinition_NPC.loaded[name] = oldDef;
        CustomContentDefinition_PlayerCharacter.loaded.Remove(art);
        p.Clamp();
        fields.Field("dialogSprite").SetValue(oldPortrait);
        fields.Field("currentExpression").SetValue(oldExpression);
        actor.dialogNudeSprite = oldAlternate;
    }

    private static Enemy TestEnemy(Vector2Int pos)
    {
        var go = Inactive("party combat fixture");
        go.transform.position = (Vector2)pos;
        go.AddComponent<SpriteRenderer>();
        go.AddComponent<EntityMover>(); go.AddComponent<PathfindingEntity>();
        var health = go.AddComponent<Damagable>();
        health.armorValues = new DamageTypeIntDictionary { [DamageType.Normal] = 0 };
        var enemy = go.AddComponent<Enemy>();
        // Each fixture only gets the attack explicitly assigned by the check.
        // A default ooze ability lets the decoy independently hit the guard during animation.
        Traverse.Create(enemy).Field("abilitySet").SetValue(AbilitySet.None);
        Traverse.Create(enemy).Field("initialized").SetValue(true);
        go.SetActive(true);
        return enemy;
    }
    private void CheckWishReplies()
    {
        const string sword = "A finely crafted blade would be a symbol of his skill and a tool he could truly rely on, something he never had growing up with hand-me-downs from the mercenaries.";
        const string book = "Despite his rough upbringing, his clever mind craves knowledge. A book on strategy or history would be a private way to sharpen his intellect.";
        const string potion = "Having nearly died as a child and survived many battles, he secretly fears a wound he can't walk away from. A healing potion would be a quiet security.";
        string reply = "```json\n[\n" +
            "{\"item\":\"sword\",\"reason\":\"" + sword + "\"},\n" +
            "{\"item\":\"book\",\"reason\":\"" + book + "\"},\n" +
            "{\"item\":\"healing potion\",\"reason\":\"" + potion + "\"}";
        var p = new Companion { WishesFulfilled = true };
        Check(Wishes.ApplyReply(p, reply, "three") && p.WishFingerprint == "three" && !p.WishesFulfilled &&
            p.Wishes.SequenceEqual(new[] { "sword | " + sword, "book | " + book, "healing potion | " + potion }),
            "The reported fenced reply keeps the sword, book and healing potion with their reasons despite the missing closing bracket");

        const string entry = """{"item":"book","reason":"The note says \"read [this] }\"."}""";
        const string wish = "book | The note says \"read [this] }\".";
        foreach (string tail in new[] { "", ",", ",{\"item\":\"oil\",\"reason\":\"par", ",{\"item\":\"oil\",\"reason\":\"complete string\"" })
            Check(Wishes.ApplyReply(p, "[" + entry + tail, "partial") && p.Wishes.SequenceEqual(new[] { wish }),
                "Only completed JSON objects survive a cut-off reply (tail length " + tail.Length + ")");
        Check(Wishes.ApplyReply(p, "Answer:\n```json\n[" + entry + "," + entry + "]\n```\n[done]", "closed") &&
            p.Wishes.SequenceEqual(new[] { wish }), "Fences, quoted delimiters, duplicate entries and trailing text preserve the correct list");
        Check(Wishes.ApplyReply(new Companion(), """[{"item":"book","reason":"The page explains ```json syntax."}]""", "bare"),
            "A literal Markdown marker inside a wish reason is ordinary text");

        p.WishesFulfilled = true;
        foreach (string bad in new[] { null, "", "no JSON", "[", "[{\"item\":\"oil\"", "[{\"item\":42,\"reason\":\"lamp\"}]",
            "[{\"item\":\"oil|bad\",\"reason\":\"lamp\"}]", "[{\"item\":\"oil\",\"reason\":\"" + new string('x', 181) + "\"}]" })
            Check(!Wishes.ApplyReply(p, bad, "bad") && p.Wishes.SequenceEqual(new[] { wish }) && p.WishFingerprint == "closed" && p.WishesFulfilled,
                "Unusable output preserves existing wishes, fulfillment and fingerprint (reply length " + (bad?.Length ?? 0) + ")");
        Check(Wishes.ApplyReply(p, "```json\n[ ]\n```", "empty") && p.Wishes.Count == 0 && !p.WishesFulfilled && p.WishFingerprint == "empty",
            "An explicit empty wish list is a successful result");
    }

    private void CheckOutfitMemory(NeuralNPC npc, Player player, Companion p)
    {
        var original = State.Capture();
        PackEntry Give(Item item, bool loan)
        {
            player.worldInventory.inventory.TryAddItem(item);
            Check(p.Accept(item, loan), "Transferred outfit fixture " + item.name);
            return p.Items.Last();
        }
        var coat = Garment("Matching coats", EquipmentSlotType.Chest);
        coat.AddItemComponent(new ItemComponent_Enchantment(ItemComponent_Enchantment.EnchantmentType.Vitality));
        coat.AddItemComponent(new ItemComponent_Durability(50));
        coat.GetItemComponent<ItemComponent_Durability>().Durability = 27;
        var loan = Give(coat, true);
        var duplicate = Give(Garment(coat.name, EquipmentSlotType.Chest), false);
        var ring = Give(Garment("Keepsake", EquipmentSlotType.Ring), false);
        p.Equip(loan, true);
        p.Equip(ring, true);
        int clothedHP = Stats.Read(p).MaxHP;
        Outfit.Change(p, false);
        Check(p.Worn.Single() == ring && loan.RedressSlot == (int)EquipmentSlotType.Chest && duplicate.RedressSlot == 0 &&
            Stats.Read(p).MaxHP == clothedHP - 10 && !p.Recruited, "Undressing a resident stows the worn copy, removes its bonus and keeps ordinary jewelry");
        State.Restore(State.Capture());
        p = State.Get(npc);
        Outfit.Change(p, true);
        var restored = p.Wears(EquipmentSlotType.Chest);
        Check(restored.Name == coat.name && restored.Loan && restored.Item.GetItemComponent<ItemComponent_Durability>().Durability == 27 &&
            p.Items.Count(e => e.Name == coat.name) == 2 && p.Wears(EquipmentSlotType.Legs)?.Name == "Linen Pants" &&
            Stats.Read(p).MaxHP == clothedHP, "After reload, redressing restores the original loan, durability, enchantment and trousers");
        Outfit.Change(p, false);
        p.Remove(restored);
        var replacement = Give(Garment("Replacement robe", EquipmentSlotType.Chest, EquipmentSlotType.Legs), false);
        p.Equip(replacement, true);
        Outfit.Change(p, true);
        Check(p.Wears(EquipmentSlotType.Chest) == replacement && p.Wears(EquipmentSlotType.Legs) == null &&
            p.Items.Count(e => e.Name == coat.name) == 1 && !Outfit.HasSetAside(p),
            "Redressing respects an intervening multi-slot replacement and cannot recreate a reclaimed loan");
        Outfit.Change(p, false);
        replacement.Sprite = "custom:unavailable:robe";
        State.Restore(State.Capture());
        p = State.Get(npc);
        replacement = p.Items.Single(e => e.Name == "Replacement robe");
        p.Equip(p.Items.Single(e => e.Name == "Linen Pants"), true);
        Check(replacement.Item == null && replacement.RedressSlot == 0 && replacement.Slot == 0,
            "Equipping trousers respects the extra slot of a stowed robe while its provider is missing");
        State.Reset();
        npc.isNude = true;
        p = State.Get(npc);
        Check(npc.isNude && !p.Worn.Any() && Outfit.HasSetAside(p), "A newly encountered undressed NPC has a starting outfit ready in the pack");
        Outfit.Change(p, true);
        Check(!npc.isNude && p.Worn.Count() == 2, "An initially undressed NPC can dress in the granted items");
        State.Restore(original);
    }

    private void CheckCustomRoster()
    {
        var original = State.Capture();
        int count = Enum.IsDefined(typeof(NPCName), "CustomNPCSlot96") ? 96 : 8;
        var actors = new List<NeuralNPC>();
        string Key(int i) => "custom:QA linen resident " + i;
        bool HasLinen(Companion p) => p.Items.Count == 2 && p.Wears(EquipmentSlotType.Chest)?.Name == "Linen Shirt" &&
            p.Wears(EquipmentSlotType.Legs)?.Name == "Linen Pants" && p.Items.All(e => e.Item.inventory == p.Pack);
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject("QA linen resident " + i);
            var handler = go.AddComponent<CustomNPCHandler>(); // Native Awake registers this handler.
            go.SetActive(false);
            handler.customContentName = i == count - 1 ? null : go.name;
            handler.slot = (NPCName)((int)NPCName.CustomNPCSlot1 + i);
            var npc = go.AddComponent<NeuralNPC>();
            // The manager assigns npcName separately from the handler's identity.
            npc.npcName = i % 2 == 0 ? handler.slot : NPCName.None;
            actors.Add(npc);
        }
        var pending = actors.Last().GetComponent<CustomNPCHandler>();
        SerializationManager.loadingSave = true;
        try { State.EnsureCustomResidents(); }
        finally { SerializationManager.loadingSave = false; }
        Check(!State.Save.People.ContainsKey(Key(0)), "The roster waits for the save to finish loading");
        State.EnsureCustomResidents();
        Check(!State.Find(actors.Last(), out _) && !State.Save.People.ContainsKey(Key(count - 1)) &&
            Enumerable.Range(0, count - 1).All(i => State.Save.People.TryGetValue(Key(i), out var p) && HasLinen(p)),
            "Inactive and unregistered residents receive their linen while the unnamed spawn waits");
        pending.customContentName = pending.gameObject.name;
        var templates = ItemLibrary.Items;
        int pantsIndex = templates.FindIndex(item => item.name == "Linen Pants");
        var pants = templates[pantsIndex];
        templates.RemoveAt(pantsIndex);
        try { State.EnsureCustomResidents(); }
        finally { templates.Insert(pantsIndex, pants); }
        var late = State.Save.People[Key(count - 1)];
        Check(!late.ReceivedStartingEquipment && late.Items.Count == 0, "An unavailable template defers the entire pair");
        State.EnsureCustomResidents();
        State.EnsureCustomResidents();
        var people = Enumerable.Range(0, count).Select(i => State.Save.People[Key(i)]).ToArray();
        Check(people.All(HasLinen) && people.SelectMany(p => p.Items).Select(e => e.Item).Distinct().Count() == 2 * count,
            count + " custom NPCs each receive a distinct physical shirt and pants exactly once");
        for (int i = 0; i < count; i++) people[i].Gold = i + 1;
        people[0].Remove(people[0].Wears(EquipmentSlotType.Chest));
        foreach (var entry in late.Items) { entry.Slot = 0; entry.SavedCoverage = null; }
        late.Clamp(); // The two carried, never-worn linens seen in older saves.
        State.Restore(State.Capture());
        for (int i = 0; i < count; i++)
            actors[i].npcName = actors[i].GetComponent<CustomNPCHandler>().slot = (NPCName)((int)NPCName.CustomNPCSlot1 + count - 1 - i);
        State.EnsureCustomResidents();
        people = Enumerable.Range(0, count).Select(i => State.Save.People[Key(i)]).ToArray();
        late = people.Last();
        Check(late.Covered == BodyCoverage.None && !late.Worn.Any() && late.Items.Count == 2 && Outfit.HasSetAside(late),
            "Loading an old never-worn linen pair offers redressing and preserves the current appearance");
        Outfit.Change(late, true);
        Check(people.Select((p, i) => p.Actor == actors[i] && p.Gold == i + 1).All(x => x) &&
            people[0].Items.Count == 1 && people.Skip(1).All(HasLinen),
            count + " custom inventories survive reassigned slots and reload, including a removed shirt and a recovered outfit");
        foreach (var npc in actors) UnityEngine.Object.DestroyImmediate(npc.gameObject);
        State.Restore(original);
    }

    private void RunChecks()
    {
        CheckWishReplies();
        Check(Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m)?.Owners.Contains(Plugin.Id) == true) >= 10, "Runtime Harmony patches installed");
        bool slots = Chainloader.PluginInfos.ContainsKey("renegadex.silverpine.additionalequipmentslots");
        bool expanded = Chainloader.PluginInfos.ContainsKey(GearMods.Expansion);
        Check(GearMods.Slots().ContainsKey(10001) == slots, "Back slot follows the installed provider");
        Check(GearMods.Expanded == expanded, "Optional modifier provider detected independently");
        var hero = Inactive("test-player").AddComponent<Player>(); Player.Instance = hero;
        WorldInfoManager.Instance = Inactive("test-world").AddComponent<WorldInfoManager>();
        hero.worldInventory = hero.gameObject.AddComponent<WorldInventory>();
        hero.worldInventory.inventory.owner = hero.gameObject;
        var actor = Inactive("test-npc").AddComponent<NeuralNPC>();
        actor.npcName = (NPCName)12;
        actor.gameObject.AddComponent<CustomNPCHandler>().customContentName = "PartyTestNPC";
        var merchant = actor.gameObject.AddComponent<WorldInventory>();
        merchant.inventory.owner = actor.gameObject; merchant.inventory.gold = 320;
        CustomContentDefinition_NPC.loaded["PartyTestNPC"] = new CustomContentDefinition_NPC
        {
            enabled = true,
            customPlayerCharacterDefinitionName = "PartyTestPC"
        };
        CustomContentDefinition_PlayerCharacter.loaded["PartyTestPC"] = new CustomContentDefinition_PlayerCharacter
        {
            racials = new List<string> { "Hollow Bones", "Thick Skin", "Night Vision" }
        };
        var p = State.Get(actor);
        Check(p.Wears(EquipmentSlotType.Chest)?.Name == "Linen Shirt" && p.Wears(EquipmentSlotType.Legs)?.Name == "Linen Pants" &&
            p.Items.Count == 2 && !p.Pinned && merchant.inventory.items.Count == 0, "Custom NPCs receive the player's native linen set in their personal inventory");
        CheckPlayerParity(hero, p, "the custom NPC's starting linen outfit");
        CheckOutfitMemory(actor, hero, p);
        p = State.Get(actor);
        foreach (var entry in p.Items.ToArray()) p.Remove(entry);
        var existing = Garment("Existing borrowed armor", EquipmentSlotType.Chest);
        hero.worldInventory.inventory.TryAddItem(existing);
        p.Accept(existing, true); p.Equip(p.Items.Single(), true);
        string legacy = State.Capture().Replace("\"ReceivedStartingEquipment\":true", "\"ReceivedStartingEquipment\":false");
        State.Restore(legacy); p = State.Get(actor);
        Check(p.Worn.Single().Name == existing.name && p.Worn.Single().Loan && p.Items.Count == 3 &&
            p.Items.Where(e => !e.Loan).All(e => e.Slot == 0), "Installing into an older save keeps the existing outfit and loan and grants the linen set in the pack");
        // Clear the starter and migration fixtures for the loan and inventory UI checks.
        foreach (var entry in p.Items.ToArray()) p.Remove(entry);
        State.Restore(State.Capture()); p = State.Get(actor);
        Check(p.Items.Count == 0 && p.ManagesOutfit && actor.isNude, "Removed starting items and the resulting appearance survive reload without a duplicate grant");
        Outfit.ApplyNativeState(p, false);
        State.Restore(State.Capture()); p = State.Get(actor);
        p.Clamp();
        Check(!actor.isNude && !EquipmentKnowledge.Describe(p).Contains("is nude") && p.Items.Count == 0,
            "A resident's native dressed appearance survives reload and stat refresh after their clothing was removed");
        Outfit.ApplyNativeState(p, true);
        CheckConversation(actor, p, merchant.inventory);
        Check(Stats.Read(p).MaxHP == 85 && Stats.Read(p).NightSight, "playerSILC racial stats and night vision resolved");
        CheckRacialIntegration(actor, p, hero);
        var armour = new Item("Test Coat", "sprite_test", "", 20, ItemCategory.Clothing, ItemSound.Cloth, 1f,
            new ItemComponent_Clothing(EquipmentSlotType.Chest, false, ItemComponent_Clothing.ClothingTier.Leather),
            new ItemComponent_SpecialVisibleClothing("A buckle sits on %HIS% shoulder"),
            new ItemComponent_Enchantment(ItemComponent_Enchantment.EnchantmentType.Vitality),
            new ItemComponent_Durability(50));
        hero.worldInventory.inventory.TryAddItem(armour);
        Check(p.Accept(armour, true) && p.Pack.ContainsItem(armour) && !hero.worldInventory.inventory.ContainsItem(armour), "Loans move the exact item into the personal pack");
        p.Equip(p.Items.Single(), true);
        hero.pronouns = Pronouns.Male;
        actor.pronouns = Pronouns.Female;
        Check(SceneText(actor).Contains(p.Name + " wears Test Coat (Chest). A buckle sits on her shoulder."),
            "Native clothing descriptions use the NPC's name, slot, and pronouns");
        Check(Stats.Read(p).MaxHP == 95 && Stats.Read(p).Armor[0] == 4 && hero.equippedItems.Count == 0, "Armor and enchantment apply only to wearer");
        p.HP = 90;
        Combat.Wear(p, armour, Stats.Read(p), 7);
        Check(armour.GetItemComponent<ItemComponent_Durability>().Durability == 43, "Gear durability uses the follower's item");
        NeuralNPC.currentActiveDialogNeuralNPC = actor;
        TypedGifts.Credit(merchant.inventory, 349, "gives you 29 gold");
        Check(p.Gold == 29 && merchant.inventory.gold == 320, "Dialogue gift credits the private purse");
        TypedGifts.Credit(merchant.inventory, 330, "pays 10 gold for the room");
        Check(p.Gold == 29 && merchant.inventory.gold == 330, "Payment credits the trader");
        p.Recruited = true;
        var bystander = Inactive("test-bystander").AddComponent<NeuralNPC>();
        bystander.npcName = NPCName.Hayden;
        Check(SceneText(bystander) == "Scene fixture." && !State.Find(bystander, out _),
            "An unrelated NPC receives no companion state and acquires no party record");
        var nativeHealth = bystander.gameObject.AddComponent<Damagable>();
        nativeHealth.HP = 1;
        Check(SceneText(bystander).Contains("critically wounded") && !State.Find(bystander, out _),
            "A non-party NPC can report an injury from their own native health");
        p.Wishes.Add("lantern | travels after dark");
        p.Items.Add(new PackEntry { Name = "Missing modded cloak", Sprite = "custom:missing:cloak", Slot = 10001, Data = "AQID" });
        string snapshot = State.Capture();
        State.Reset(); State.Restore(snapshot);
        p = State.Get(actor);
        var coat = p.Items.Single(e => e.Loan);
        Check(p.Gold == 29 && p.HP == 90 && p.Recruited && p.Wishes.Count == 1 && coat.Item.GetItemComponent<ItemComponent_Durability>().Durability == 43, "Pack, loan, wishes, health, purse and roster round-trip");
        Check(p.Items.Last().Item == null && p.Items.Last().Data == "AQID" && p.Items.Last().Slot == 10001, "Unavailable content and slot survive load");
        Check(Stats.Read(p).MaxHP == 95 && p.Worn.Count() == 1, "Reload applies equipment once");
        coat.Slot = 0; p.Clamp();
        CheckPlayerParity(hero, p, "removing the last garment");
        Check(Stats.Read(p).MaxHP == 85 && p.HP == 85, "Unequip clamps current HP");
        p.Equip(coat, true); Check(p.HP == 85, "Re-equipping does not heal");
        CheckPlayerParity(hero, p, "native chest armor");
        var dormant = new PackEntry { Name = "Absent leg garment", Sprite = "custom:absent:lining", Slot = (int)EquipmentSlotType.Legs,
            SavedCoverage = BodyCoverage.Waist, Data = "AQID" };
        p.Items.Add(dormant); p.Clamp();
        Check(p.Covered == (BodyCoverage.Chest | BodyCoverage.Waist), "A temporarily unavailable garment retains its saved coverage");
        dormant.Slot = 0; p.Clamp();
        Check(SceneText(actor).Contains("uncovered below the waist"), "A single shirt leaves the waist uncovered");
        dormant.Slot = (int)EquipmentSlotType.Legs;
        var wrap = Garment("Fixture wrap", EquipmentSlotType.Legs);
        hero.worldInventory.inventory.TryAddItem(wrap); p.Accept(wrap, false); p.Equip(p.Items.Last(), true);
        Check(dormant.Slot == 0 && dormant.Data == "AQID", "Replacing unavailable gear releases its slot while retaining ownership");
        p.Items.Remove(dormant);
        CheckPlayerParity(hero, p, "separate shirt and trousers");
        coat.Slot = 0; p.Clamp();
        Check(SceneText(actor).Contains("chest is uncovered") && !actor.isNude, "Removing only the shirt describes partial coverage");
        var robe = Garment("Fixture robe", EquipmentSlotType.Chest, EquipmentSlotType.Legs);
        hero.worldInventory.inventory.TryAddItem(robe); p.Accept(robe, false); p.Equip(p.Items.Last(), true);
        CheckPlayerParity(hero, p, "a garment that covers the other slot through its accessory");
        p.Remove(p.Items.Single(e => e.Item == robe)); p.Remove(p.Items.Single(e => e.Item == wrap));
        p.Equip(coat, true);
        var healing = new Item("Remedy", "sprite_heal", "", 5, ItemCategory.Potion, ItemSound.None, 0, new ItemComponent_Potion(1f, AlchemyEffectType.Healing));
        Check(Supplies.Healing(healing) && !Supplies.Healing(armour), "Consumables recognized by components");
        Check(TypedGifts.Personal("hands you 12 gold") && !TypedGifts.Personal("pays the fine"), "Gift clauses distinguished from service payments");
        var seller = Inactive("test-trader").AddComponent<NeuralNPC>();
        seller.npcName = NPCName.Hayden;
        var till = seller.gameObject.AddComponent<WorldInventory>().inventory;
        till.owner = seller.gameObject;
        healing.AddItemComponent(new ItemComponent_VendorItem(seller.npcName));
        till.TryAddItem(healing);
        int price = healing.GetFinalValue();
        p.Gold = price + 20;
        Market.Trade(p, seller, null);
        Check(p.Pack.ContainsItem(healing) && !till.ContainsItem(healing) && p.Gold == 20 && till.gold == price, "NPC purchase moves the real stock and pays only the merchant");
        Check(Supplies.Heal(p, Stats.Read(p)) && !p.Pack.ContainsItem(healing) && p.HealingTurns == 10, "Healing uses one real potion and starts its effect");
        p.HP = 1;
        Check(SceneText(actor).Contains("critically wounded") && SceneText(actor).Contains("healing potion"), "Dialogue reflects critical health and an active healing potion");
        Combat.ApplyDamage(p, 10000, DamageType.Normal);
        Check(p.Down && p.HP == 0 && p.HealingTurns == 0, "Lethal hit incapacitates even when armor breaks on that hit");
        Combat.ApplyDamage(p, 10, DamageType.Normal);
        Check(p.Down && p.Actor == actor && p.Gold == 20, "Downed follower keeps identity, pack and purse");
        State.Restore(State.Capture()); p = State.Get(actor);
        Check(p.Down && p.HP == 0, "Downed state persists");
        Check(SceneText(actor).Contains("incapacitated") && !SceneText(actor).Contains("healing potion"), "The reloaded downed NPC knows they cannot stand or fight");
        Supplies.Revive(p, helpedByPlayer: true);
        Check(!p.Down && p.HP == Stats.Read(p).MaxHP / 2, "Essential recovery restores partial health");
        string recovered = SceneText(actor);
        Check(recovered.Contains("back to their feet") && recovered.Contains("player recently helped") && recovered.Contains("badly wounded") &&
            !recovered.Contains("incapacitated"), "The next reply reflects being helped up and the remaining injury");
        p.LastRevivedTurn -= 7;
        p.HP = p.LastMaxHP;
        Check(SceneText(actor).Contains("uninjured") && !SceneText(actor).Contains("back to their feet"), "Recovery and injury descriptions expire from the current scene");
        var pastry = new Item("Pastry", "pastry", "", 3, ItemCategory.Food, ItemSound.None, 0,
            new ItemComponent_Edible(8, 0, 3));
        hero.worldInventory.inventory.TryAddItem(pastry); p.Accept(pastry, false);
        p.Energy = 20; p.Sanity = 70;
        Supplies.Snack(p, false);
        Check(!p.Pack.ContainsItem(pastry) && p.Energy == 28 && p.Sanity == 73, "Eating consumes the actual pastry and affects the NPC");
        var lamp = new Item("Lantern", "lamp", "", 6, ItemCategory.Tool, ItemSound.None, 0,
            new ItemComponent_Lantern(30), new ItemComponent_Durability(100));
        var oil = new Item("Oil", "oil", "", 2, ItemCategory.Tool, ItemSound.None, 0, new ItemComponent_LanternOil());
        hero.worldInventory.inventory.TryAddItem(lamp); p.Accept(lamp, false);
        hero.worldInventory.inventory.TryAddItem(oil); p.Accept(oil, false);
        var fuel = lamp.GetItemComponent<ItemComponent_Durability>();
        var lantern = lamp.GetItemComponent<ItemComponent_Lantern>();
        var light = actor.GetComponent<LightAttacher>();
        fuel.Durability = 12;
        Supplies.MaintainLantern(p, lantern, fuel, light, true);
        Check(fuel.Durability == 100 && !p.Pack.ContainsItem(oil) && Fields.Read<bool>(lantern, "lit"), "Low lantern refills from the private pack and lights its owner");
        Combat.Wear(p, lamp, Stats.Read(p), 4);
        Supplies.MaintainLantern(p, lantern, fuel, light, false);
        Check(!Fields.Read<bool>(lantern, "lit") && fuel.Durability == 96, "Burned oil stays spent after extinguishing the lantern");
        // Reset the original test coat for the optional integration checks.
        p.Equip(p.Items.Single(e => e.Loan), true);
        if (Chainloader.PluginInfos.TryGetValue(GearMods.Loader, out var loader))
        {
            var api = loader.Instance.GetType().Assembly.GetType("SilverpineMods.CustomItemLoader.CustomItemApi");
            var args = new object[] { slots ? "party.test:cape" : "party.test:coat", null };
            Check(api.GetMethod("TryCreateItem").Invoke(null, args) is true, "Actual custom pack item registered");
            var modded = (Item)args[1];
            hero.worldInventory.inventory.TryAddItem(modded);
            Check(p.Accept(modded, true) && p.Equip(p.Items.Last(), false), "Custom gear can be transferred and equipped");
            Check(p.Items.Last().Slot == (slots ? 10001 : (int)EquipmentSlotType.Chest), "Correct custom or native slot resolved");
            Check(SceneText(actor).Contains(p.Name + " wears " + modded.name + (slots ? " (Back)." : " (Chest).")),
                "Custom equipment is attributed to the wearer with the registered slot label");
            bool revealing = Chainloader.PluginInfos.ContainsKey(GearMods.Revealing);
            Check(SceneText(actor).Contains("silver stitching on her shoulder") == revealing,
                "Authored appearance detail uses the NPC's pronouns when its provider is installed");
            var stats = Stats.Read(p);
            Check(stats.MaxHP == (slots ? 107 : 97) && stats.Armor[(int)DamageType.Fire] >= 3, "Loader attribute bonuses combine with wearer traits");
            Check(Math.Abs(stats.Speed - (expanded ? .25f : 0)) < .001f, "Expansion stats follow actual provider availability");
            if (slots)
            {
                var outfit = new Companion();
                outfit.Bind(actor);
                void EquipTestItem(string id)
                {
                    object[] request = { "party.test:" + id, null };
                    Check(api.GetMethod("TryCreateItem").Invoke(null, request) is true, "Loaded garment " + id);
                    var garment = (Item)request[1];
                    hero.worldInventory.inventory.TryAddItem(garment);
                    Check(outfit.Accept(garment, false) && outfit.Equip(outfit.Items.Last(), true), "Equipped garment " + id);
                }
                EquipTestItem("under");
                CheckPlayerParity(hero, outfit, "an under-top with the current providers");
                Check(!EquipmentKnowledge.Describe(outfit).Contains("blue ribbon"), "Underlayer detail follows the provider's visibility rule");
                EquipTestItem("coat");
                Check(EquipmentKnowledge.Describe(outfit, observed: true, compact: true).Contains("Party Check Underlayer") == revealing,
                    "Group appearance exposes the underlayer through a configured open coat and hides it under an opaque coat");
                Check(EquipmentKnowledge.Describe(outfit).Contains("blue ribbon circles her sleeve") == revealing,
                    "A configured open outer garment shows the NPC's underlayer detail");
                CheckPlayerParity(hero, outfit, "outer and inner layers together");
                EquipTestItem("lining");
                CheckPlayerParity(hero, outfit, "an ordinary under-waist beneath the outfit");
                Check(outfit.Covered.HasFlag(BodyCoverage.Waist) && !EquipmentKnowledge.Describe(outfit).Contains("uncovered below the waist"),
                    "An unconfigured under-waist keeps its normal coverage");
                EquipTestItem("mantle");
                if (revealing) Check(!EquipmentKnowledge.Describe(outfit, observed: true, compact: true).Contains("Party Check Underlayer"),
                    "An opaque custom-slot mantle hides the underlayer from other participants");
                CheckPlayerParity(hero, outfit, "a custom back garment with explicit coverage");
                Check(outfit.Covered.HasFlag(BodyCoverage.Chest), "An opaque garment retains coverage beside an open garment");
                var layers = outfit.Worn.ToDictionary(e => e, e => e.Slot);
                Outfit.Change(outfit, false);
                Check(outfit.Covered == BodyCoverage.None && layers.All(pair => pair.Key.Slot == 0 && pair.Key.RedressSlot == pair.Value),
                    "Dialogue undress stows custom slots and all underlayers");
                Outfit.Change(outfit, true);
                Check(layers.All(pair => pair.Key.Slot == pair.Value && pair.Key.RedressSlot == 0),
                    "Dialogue redress restores every custom layer to its original slot");
            }
        }
        CheckCustomRoster();
        p = State.Get(actor);
        string handoff = Path.Combine(Paths.GameRootPath, "equipment-roundtrip.json");
        if (File.Exists(handoff))
        {
            State.Restore(File.ReadAllText(handoff));
            p = State.Get(actor);
            var cloak = p.Items.Single(e => e.Sprite == "custom:party.test:cape");
            Check(cloak.Slot == 0 && cloak.RedressSlot == 10001 && (cloak.Item != null) == slots, "Previous installation's stowed cloak remembers its custom slot");
            Outfit.Change(p, true);
            Check(cloak.Slot == 10001, "The remembered custom slot is restored even while its provider is absent");
            if (cloak.Item != null)
                Check(cloak.Item.GetItemComponent<ItemComponent_Durability>().Durability == 19 && Math.Abs(Stats.Read(p).Speed - .25f) < .001f, "Restored cloak keeps its durability and a single regeneration of its modifiers");
            Outfit.Change(p, false);
            File.WriteAllText(handoff, State.Capture());
        }
        else if (slots && expanded)
        {
            var cloak = p.Items.Last().Item;
            var durability = cloak.GetItemComponent<ItemComponent_Durability>();
            durability.Durability = 19;
            Outfit.Change(p, false);
            File.WriteAllText(handoff, State.Capture());
        }
    }
}
