using System;
using System.Collections.Generic;
using System.Linq;
using Silverpine.ModdingTools;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static CompanionParty.PartyLayout;

namespace CompanionParty;

internal static partial class PartyUI
{
    private enum Page { Roster, Inventory, Equipment, Orders }
    private static RectTransform gameplayCanvas, root, hud, overlay, panel, body;
    private static Vector2 hostSize;
    private static float panelWidth;
    private static DialogBox sourceDialog;
    private static int lastCoveredFrame = -2;
    private static GameObject previousSelection;
    private static Companion selected;
    private static PackEntry preview;
    private static Page page;
    private static bool giftOnly, nearLast, downLast;
    private static string message;
    private static TextMeshProUGUI summary, followerGold, playerGold;
    private static ScrollRect followerList, playerList;
    private static RectTransform packs, details;
    private static Item inspected;
    private static Inventory inspectedPack;
    private static Button inspectedButton;
    private static Vector2 packOffsets;
    private static ModToolSession session;
    private static readonly List<HudRow> rows = new();
    private static readonly List<Companion> roster = new();
    private static Inventory watchedPlayer, watchedFollower;
    private static bool packsDirty;
    private static int shownHP, shownMax, shownGold, shownWallet;
    internal static bool Opened => overlay;
    internal static bool Covers(DialogBox dialog) => Opened && sourceDialog == dialog;
    private static bool Visible(Behaviour menu) => menu && menu.isActiveAndEnabled;

    internal static void HandleEscape(bool pressed)
    {
        if (!Opened) return;
        if (Visible(GenericListUI.Instance) || Visible(TextInputUI.Instance) || Visible(ReadingUI.Instance) ||
            Visible(CraftingUI.Instance) || Visible(MarketUI.Instance) || Visible(WaitUI.Instance) ||
            Visible(PayUI.Instance) || (BlackScreen.Instance && BlackScreen.Instance.IsActive()) ||
            (PauseMenuManager.Instance.open && session == null) || (DialogBox.Instance.isOpen && !sourceDialog))
            lastCoveredFrame = Time.frameCount;
        // The upper menu may process its own Escape earlier in this frame.
        if (pressed && Time.frameCount > lastCoveredFrame + 1)
        {
            if (details) ClearInspection(); else Close();
        }
    }

    private sealed class HudRow
    {
        internal Companion Person;
        internal TextMeshProUGUI Label;
        internal int HP, Max;
        internal string Name, Status;
        internal Image Fill;
    }

    private static void EnsureCanvas()
    {
        PartyRuntime.Ensure(Player.Instance);
        if (root) return;
        gameplayCanvas = Rect("Party gameplay canvas", null);
        var canvas = gameplayCanvas.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = -1;
        var scaler = gameplayCanvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720); scaler.matchWidthOrHeight = 1f;
        gameplayCanvas.gameObject.AddComponent<GraphicRaycaster>();
        root = Rect("Companion Party UI", gameplayCanvas);
        Stretch(root);
    }

    // A window launched by a menu belongs just above that menu's own contents.
    // Leave sibling menus (including the debug list) and higher game canvases in place.
    private static void HostWindow()
    {
        Transform host = null;
        int index = -1;
        if (session != null && PauseMenuManager.Instance)
        {
            var inventory = PauseMenuManager.Instance.transform;
            if (inventory.parent && inventory.parent.GetComponent<Canvas>())
            { host = inventory.parent; index = inventory.GetSiblingIndex() + 1; }
        }
        else if (sourceDialog && sourceDialog.GetComponent<Canvas>())
            host = sourceDialog.transform;
        if (!host) return;
        root.SetParent(host, false);
        if (index >= 0) root.SetSiblingIndex(index);
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.anchoredPosition = Vector2.zero;
        hostSize = Vector2.zero;
        FitToHost();
    }

    private static void FitToHost()
    {
        if (!root || root.parent == gameplayCanvas) return;
        var size = ((RectTransform)root.parent).rect.size;
        if (size == hostSize || size.y <= 0) return;
        hostSize = size;
        float scale = size.y / 720f;
        root.localScale = new Vector3(scale, scale, 1);
        root.sizeDelta = size / scale;
    }

    internal static void Refresh()
    {
        FitToHost();
        if (Opened && panel && panelWidth != root.rect.width) FitPanel();
        if (Opened && selected != null)
        {
            if (Near() != nearLast || selected.Down != downLast || packsDirty ||
                watchedPlayer != Player.Instance.worldInventory.inventory || watchedFollower != selected.Pack ||
                (details && !StillInPack())) Rebuild();
            if (followerGold && shownGold != selected.Gold) followerGold.text = Gold(selected.Gold);
            if (playerGold && shownWallet != watchedPlayer.gold)
            {
                shownWallet = watchedPlayer.gold;
                playerGold.text = (page == Page.Orders ? "  Your gold    " : "") + Gold(shownWallet);
            }
            UpdateSummary();
            if (details) FitInspector();
        }
        bool show = !Opened && !PauseMenuManager.Instance.open && !DialogBox.Instance.isOpen;
        if (!show) { if (hud && hud.gameObject.activeSelf) hud.gameObject.SetActive(false); return; }
        roster.Clear();
        foreach (var p in State.Save.People.Values)
            if (p.Recruited) roster.Add(p);
        if (roster.Count == 0) { if (hud && hud.gameObject.activeSelf) hud.gameObject.SetActive(false); return; }
        EnsureCanvas();
        bool changed = !hud || rows.Count != roster.Count;
        for (int i = 0; !changed && i < rows.Count; i++) changed = rows[i].Person != roster[i];
        if (changed) BuildHud(roster);
        if (!hud.gameObject.activeSelf) hud.gameObject.SetActive(true);
        foreach (var row in rows)
        {
            var p = row.Person;
            int max = Math.Max(1, p.LastMaxHP);
            string status = p.Down ? "   Downed" : !p.Actor ? "   Away" : "";
            if (row.HP == p.HP && row.Max == max && row.Status == status && row.Name == p.Name) continue;
            row.HP = p.HP; row.Max = max; row.Status = status; row.Name = p.Name;
            row.Label.text = $"{p.Name}   {p.HP}/{max}" + status;
            float fraction = Mathf.Clamp01((float)p.HP / max);
            row.Fill.rectTransform.anchorMax = new Vector2(fraction, 1);
            row.Fill.color = fraction < .33f ? new Color(1, .29f, .22f) : new Color(.45f, .95f, .52f);
        }
    }

    private static void BuildHud(List<Companion> roster)
    {
        if (hud) Remove(hud.gameObject);
        rows.Clear(); hud = Rect("Party HUD", root);
        hud.anchorMin = hud.anchorMax = new Vector2(0, .73f); hud.pivot = new Vector2(0, 1);
        hud.anchoredPosition = new Vector2(12, 0);
        hud.sizeDelta = new Vector2(248, Math.Min(465, 42 + roster.Count * 54));
        UseInventoryStyle(); Frame(hud, true);
        var title = Button(hud, "Party controls", () => OpenRoster());
        var header = (RectTransform)title.transform; header.anchorMin = new Vector2(0, 1); header.anchorMax = Vector2.one;
        header.pivot = new Vector2(.5f, 1); header.anchoredPosition = new Vector2(0, -4); header.sizeDelta = new Vector2(-8, 32);
        var viewport = Rect("Followers", hud); Stretch(viewport, 4, 40, 4, 4);
        var content = Scroll(viewport);
        foreach (var p in roster)
        {
            var r = Rect(p.Name, content); Size(r, 50);
            var b = r.gameObject.AddComponent<Button>(); b.targetGraphic = Face(r, Control);
            b.onClick.AddListener(() => ShowPerson(p, Page.Orders));
            var label = Rect("Name and health", r); Stretch(label, 9, 0, 7, 18);
            var track = Rect("Health bar", r); track.anchorMin = Vector2.zero; track.anchorMax = new Vector2(1, 0);
            track.offsetMin = new Vector2(6, 3); track.offsetMax = new Vector2(-6, 21);
            rows.Add(new HudRow { Person = p, Label = Fit(Text(label, "")), Fill = Meter(track, Color.green) });
        }
    }

    internal static void OpenRoster(ModToolSession tool = null)
    {
        if (!Plugin.Ready) { tool?.Close(); return; }
        ClearInspection();
        if (tool != null && tool != session)
        {
            Close(); session = tool;
            tool.Closed += Close;
        }
        selected = null; giftOnly = false; page = Page.Roster; preview = null; message = "";
        Show();
    }
    internal static void Open(NeuralNPC npc, bool onlyGive = false)
    {
        if (!Opened && DialogBox.Instance && DialogBox.Instance.isOpen) sourceDialog = DialogBox.Instance;
        ShowPerson(State.Get(npc), Page.Inventory, onlyGive);
    }
    private static void ShowPerson(Companion p, Page destination, bool onlyGive = false)
    {
        ClearInspection();
        followerList = playerList = null; packOffsets = Vector2.zero;
        selected = p; giftOnly = onlyGive; page = destination; preview = null; message = "";
        Show();
    }
    private static void Show()
    {
        EnsureCanvas();
        if (hud) hud.gameObject.SetActive(false);
        if (!overlay)
        {
            HostWindow();
            previousSelection = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            overlay = Rect("Party window", root); Stretch(overlay);
            Background(overlay, new Color(0, 0, 0, .64f));
        }
        Rebuild();
    }
    internal static void Close()
    {
        ClearInspection();
        if (overlay) Remove(overlay.gameObject);
        overlay = panel = body = packs = null; summary = followerGold = playerGold = null; selected = null; preview = null;
        followerList = playerList = null; packOffsets = Vector2.zero;
        WatchPacks();
        sourceDialog = null;
        if (root && gameplayCanvas && root.parent != gameplayCanvas)
        {
            root.SetParent(gameplayCanvas, false);
            root.localScale = Vector3.one;
            Stretch(root);
        }
        var tool = session; session = null;
        if (tool != null) { tool.Closed -= Close; tool.Close(); }
        if (previousSelection && previousSelection.activeInHierarchy && EventSystem.current)
            EventSystem.current.SetSelectedGameObject(previousSelection);
        previousSelection = null;
    }
    internal static void Release()
    {
        Close();
        if (gameplayCanvas) Remove(gameplayCanvas.gameObject);
        gameplayCanvas = root = hud = null; rows.Clear(); roster.Clear();
    }
    private static bool Near() => selected != null && selected.Actor && Player.Instance &&
        State.Near(selected.Actor, Player.Instance.transform, 3);
    private static void UpdateSummary(bool force = false)
    {
        if (!summary || selected == null) return;
        var p = selected;
        if (!force && p.HP == shownHP && p.LastMaxHP == shownMax && p.Gold == shownGold) return;
        shownHP = p.HP; shownMax = p.LastMaxHP; shownGold = p.Gold;
        summary.richText = Native;
        summary.text = (p.Down ? "Downed     " : "") + $"HP  {p.HP}/{p.LastMaxHP}" +
            (page == Page.Inventory ? "" : $"      {Gold(p.Gold)}      Bulk  {p.Pack.GetBulk():0.##}/{p.Pack.maxBulk}");
    }
    // Inventory events can fire more than once, mid-transfer. Refresh on the
    // next display tick, after the pack entries and equipment agree.
    private static void PackChanged() => packsDirty = true;
    private static void WatchPacks()
    {
        if (watchedPlayer != null) watchedPlayer.OnInventoryChanged -= PackChanged;
        if (watchedFollower != null) watchedFollower.OnInventoryChanged -= PackChanged;
        watchedFollower = selected?.Pack;
        watchedPlayer = selected != null ? Player.Instance.worldInventory.inventory : null;
        if (watchedPlayer != null) watchedPlayer.OnInventoryChanged += PackChanged;
        if (watchedFollower != null) watchedFollower.OnInventoryChanged += PackChanged;
        shownWallet = watchedPlayer?.gold ?? 0;
        packsDirty = false;
    }
    internal static void RefreshSkillBenefits()
    {
        if (Opened && (page == Page.Roster || selected?.Recruited == true)) Rebuild();
    }
    private static void FitPanel()
    {
        panelWidth = root.rect.width;
        float width = page == Page.Inventory ? 1200 : 880;
        panel.anchorMin = panel.anchorMax = new Vector2(.5f, .5f);
        panel.anchoredPosition = Vector2.zero;
        panel.sizeDelta = new Vector2(Math.Min(panelWidth * .94f, width), 568);
        if (page == Page.Orders || page == Page.Roster)
        {
            // Compact lists shrink to their rows. Large parties keep a scrollable viewport.
            var layout = body.GetComponent<VerticalLayoutGroup>();
            layout.CalculateLayoutInputHorizontal();
            layout.CalculateLayoutInputVertical();
            float chrome = page == Page.Roster ? 96 : 94 + (!nearLast || !string.IsNullOrEmpty(message) ? 30 : 0);
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Min(510, chrome + layout.preferredHeight));
        }
    }
    private static void Rebuild()
    {
        if (!overlay) return;
        UseInventoryStyle();
        if (followerList && playerList)
            packOffsets = new Vector2(followerList.content.anchoredPosition.y, playerList.content.anchoredPosition.y);
        followerList = playerList = null;
        WatchPacks();
        if (page != Page.Inventory || !StillInPack()) ClearInspection();
        if (page != Page.Equipment) preview = null;
        packs = details = null; inspectedButton = null;
        if (panel) Remove(panel.gameObject);
        panel = Rect("Party panel", overlay);
        Vertical(panel, 2);
        var tabs = Row(panel);
        tabs.GetComponent<HorizontalLayoutGroup>().spacing = 1;
        if (selected != null && !giftOnly)
        {
            Button(tabs, "Party", () => OpenRoster());
            foreach (var tab in new[] { Page.Orders, Page.Inventory, Page.Equipment })
                Button(tabs, tab.ToString(), () => { if (page != tab) { page = tab; message = ""; Rebuild(); } }, chosen: tab == page);
        }
        else
        {
            string title = giftOnly ? "Gift an item" : "Party controls";
            var heading = Rect(title, tabs); Size(heading, 36); Frame(heading);
            var label = Rect("Title", heading); Stretch(label);
            Text(label, title, 21).alignment = TextAlignmentOptions.Center;
        }
        Button(tabs, "Close", Close, 100);

        var frame = Rect("Party page", panel);
        frame.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
        Frame(frame, true); Vertical(frame, 3);
        frame.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(6, 6, 5, 6);
        summary = followerGold = playerGold = null;
        nearLast = Near(); downLast = selected?.Down ?? false;
        if (selected != null)
        {
            var heading = Row(frame, 34);
            var title = Fit(TextField(heading, selected.Name, 21));
            title.margin = new Vector4(8, 0, 0, 0);
            summary = Fit(TextField(heading, "", 18));
            summary.alignment = TextAlignmentOptions.Right;
            summary.margin = new Vector4(0, 0, 8, 0);
            UpdateSummary(true);
        }
        var viewport = Rect("Page", frame);
        viewport.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
        body = page == Page.Inventory || page == Page.Equipment ? viewport : Scroll(viewport);
        switch (page)
        {
            case Page.Roster: Roster(frame); break;
            case Page.Inventory: Inventory(); break;
            case Page.Equipment: Equipment(); break;
            case Page.Orders: Orders(); break;
        }
        if (selected != null && !nearLast) Notice(frame, "Move closer to exchange items or give orders.");
        else if (!string.IsNullOrEmpty(message)) Notice(frame, message);
        FitPanel();
        if (details) FitInspector();
        if (page == Page.Inventory && packOffsets.sqrMagnitude > 0)
        {
            // Rows have fixed heights and top pivots. Restore pixel offsets before
            // layout so ScrollRect clamps them against the new bounds on its own pass.
            followerList.content.anchoredPosition = new Vector2(0, packOffsets.x);
            playerList.content.anchoredPosition = new Vector2(0, packOffsets.y);
        }
    }
    private static TextMeshProUGUI TextField(Transform parent, string text, float size)
    {
        var rect = Rect("Text", parent); Size(rect, 32, 0);
        rect.GetComponent<LayoutElement>().flexibleWidth = 1;
        return Text(rect, text, size);
    }
    private static void Notice(Transform parent, string text)
    {
        var label = Fit(Line(parent, text, 27));
        label.alignment = TextAlignmentOptions.Center;
        label.color = new Color(1, .88f, .53f);
    }
    private static void Roster(Transform frame)
    {
        int count = 0;
        foreach (var p in State.Save.People.Values)
        {
            if (!p.Recruited) continue;
            ++count;
            var button = Button(body, $"{p.Name}    {p.HP}/{p.LastMaxHP}    {(p.Down ? "Downed" : p.Order)}", () => ShowPerson(p, Page.Orders), chosen: true);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.text = p.Name; label.alignment = TextAlignmentOptions.Left;
            label.rectTransform.offsetMax = new Vector2(-215, 0);
            var status = Rect("Status", button.transform); Stretch(status, 0, 0, 10);
            Text(status, $"{p.HP}/{p.LastMaxHP} HP     {(p.Down ? "Downed" : !p.Actor ? "Away" : p.Order)}", 18).alignment = TextAlignmentOptions.Right;
        }
        if (count == 0) Notice(body, "Talk to an NPC and choose Travel with me to recruit them.");
        var setting = Plugin.EquipmentInDialogue;
        Button(frame, "NPC equipment in dialogue (" + (setting.Value ? "on" : "off") + ")", () =>
        {
            setting.Value = !setting.Value;
            Rebuild();
        }, chosen: setting.Value);
    }
    private static void LocalButton(Transform parent, string label, Action action, float width = -1, bool enabled = true, bool chosen = false)
    {
        var owner = selected;
        var view = panel;
        var b = Button(parent, label, () =>
        {
            if (!view || view != panel || !parent || !parent.gameObject.activeInHierarchy || owner != selected) return;
            if (!Near()) { Rebuild(); return; }
            action();
            if (Opened) Rebuild();
        }, width, chosen);
        b.interactable = nearLast && enabled;
    }
    private static void Orders()
    {
        var p = selected;
        if (CompanionBattleApi.OpenOrders != null)
            LocalButton(body, "Battle orders", () => { var npc = p.Actor; Close(); CompanionBattleApi.OpenOrders?.Invoke(npc); });
        if (p.Down)
        {
            LocalButton(body, "Help up", () => {
                Supplies.Revive(p, helpedByPlayer: true); Close(); if (DialogBox.Instance.isOpen) DialogBox.Instance.EndDialog();
                ActionQueue.Instance.RequestProcessTurn("Help companion up");
            });
            return;
        }
        var orders = Row(body);
        LocalButton(orders, "Guard me", () => p.Order = "Guard", chosen: p.Order == "Guard");
        LocalButton(orders, "Assist my target", () => p.Order = "Assist", chosen: p.Order == "Assist");
        Notice(body, p.Order == "Assist" ? "Fights the enemy you last attacked." : "Fights nearby threats and prioritizes an enemy attacking this follower.");
        LocalButton(body, "Keep my equipment choices  " + (p.Pinned ? "(on)" : "(off)"), () => p.Pinned = !p.Pinned, chosen: p.Pinned);
        var goldRow = Row(body);
        playerGold = TextField(goldRow, $"  Your gold    {Gold(shownWallet)}", 18);
        playerGold.richText = Native;
        var amount = Rect("Gold amount", goldRow); Size(amount, 36, 100);
        var field = amount.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = Frame(amount, true);
        var value = Rect("Amount", amount); Stretch(value, 7, 0, 7, 0);
        field.textViewport = amount; field.textComponent = Text(value, "1"); field.textComponent.alignment = TextAlignmentOptions.Center;
        field.contentType = TMP_InputField.ContentType.IntegerNumber; field.characterLimit = 10;
        field.SetTextWithoutNotify("1"); field.interactable = nearLast;
        LocalButton(goldRow, "Give gold", () => {
            if (int.TryParse(field.text, out int n) && Plugin.TryGiftGold(p.Actor, n)) message = $"Gave {p.Name} {n} gold.";
            else message = "Enter a positive amount you can give.";
        }, 100);
        LocalButton(body, "Return to your routine", () => { PartyApi.Dismiss(p.Actor); Close(); });
    }
    internal static string DescribePack(Companion p)
    {
        var names = p.Items.Where(e => e.Slot == 0 && e.Item != null && e.Visible).GroupBy(e => e.Name).Select(g => g.Key + " x" + g.Count());
        var lamp = p.Items.FirstOrDefault(e => e.KnownPossession && Supplies.Has<ItemComponent_Lantern>(e.Item))?.Item;
        var fuel = lamp?.GetItemComponent<ItemComponent_Durability>();
        string report = $"{p.Name}'s personal belongings: {string.Join(", ", names.Take(50))}. Personal gold: {p.Gold}.";
        if (fuel != null) report += $" Lantern fuel: {fuel.Durability:0}/{fuel.maxDurability:0}.";
        if (p.Wishes.Count > 0) report += " Private wishes: " + string.Join("; ", p.Wishes) + ".";
        return report;
    }
}
