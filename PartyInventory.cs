using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static CompanionParty.PartyLayout;

namespace CompanionParty;

internal static partial class PartyUI
{
    private static Color inspectedTint;
    private static string Gold(int amount) => Native ? amount + InventoryUI.GOLD_SPRITE : amount + " gold";

    private static void Inventory()
    {
        var p = selected;
        packs = Rect("Packs", body); Stretch(packs);
        followerList = PackPane(p.Name + "’s pack", true, p.Pack);
        playerList = PackPane("Your pack", false, watchedPlayer);
        // Keep one row per physical copy. Identically named items can have
        // different owners, wear, enchantments or loan agreements.
        foreach (var item in watchedPlayer.items)
        {
            if (!PackEntry.IsVisibleName(item?.name)) continue;
            bool worn = Player.Instance.equippedItems.TryGetValue(item.GetEquipmentSlotType(), out var gear) && gear == item;
            ItemRow(playerList.content, item, watchedPlayer, worn, false);
        }
        foreach (var entry in p.Items)
        {
            if (!entry.Visible) continue;
            if (entry.Item == null) { Line(followerList.content, entry.Name + " (content unavailable)", 36); continue; }
            ItemRow(followerList.content, entry.Item, p.Pack, entry.Slot != 0, entry.Loan);
        }
        if (playerList.content.childCount == 0) Notice(playerList.content, "Empty");
        if (followerList.content.childCount == 0) Notice(followerList.content, "Empty");
        if (inspectedButton) ShowInspection();
        else if (inspected != null) ClearInspection();
    }

    private static RectTransform Column(Transform parent, string name, bool left)
    {
        var pane = Rect(name, parent);
        pane.anchorMin = new Vector2(left ? 0 : .5f, 0);
        pane.anchorMax = new Vector2(left ? .5f : 1, 1);
        pane.offsetMin = new Vector2(left ? 0 : 1, 0);
        pane.offsetMax = new Vector2(left ? -1 : 0, 0);
        Frame(pane); Vertical(pane, 1);
        pane.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(4, 4, 4, 4);
        return pane;
    }

    private static ScrollRect PackPane(string heading, bool left, Inventory pack)
    {
        var pane = Column(packs, left ? "Follower pack" : "Player pack", left);
        var header = Row(pane, 36);
        var name = Fit(TextField(header, heading, 20));
        name.margin = new Vector4(6, 0, 0, 0);
        var wallet = Rect("Gold", header); Size(wallet, 34, 96);
        var gold = Fit(Text(wallet, Gold(pack.gold), 20)); gold.richText = Native;
        if (left) followerGold = gold; else playerGold = gold;
        gold.alignment = TextAlignmentOptions.Right; gold.margin = new Vector4(0, 0, 6, 0);
        var list = Rect("Items", pane);
        list.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
        Scroll(list, 0, pack: true);
        float bulk = pack.GetBulk();
        var meter = Rect("Bulk bar", pane); Size(meter, 23);
        var fill = Meter(meter, bulk > pack.maxBulk ? Color.red : Color.yellow);
        fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(bulk / Mathf.Max(1, pack.maxBulk)), 1);
        fill.enabled = bulk > 0;
        var value = Rect("Bulk", meter); Stretch(value, 6, 0, 6);
        string icon = Native ? "<sprite=\"sprite_ui_coin\" name=\"weight\">" : " bulk";
        var label = Text(value, $"{bulk:0.##}/{pack.maxBulk}" + icon, 14);
        label.richText = Native; label.alignment = TextAlignmentOptions.Right;
        return list.GetComponent<ScrollRect>();
    }

    private static void ItemRow(Transform parent, Item item, Inventory owner, bool worn, bool loan)
    {
        var row = Rect(item.name + (worn ? " (equipped)" : loan ? " (loan)" : ""), parent);
        Size(row, 36);
        var button = row.gameObject.AddComponent<Button>();
        var tint = worn ? Equipped : Control;
        button.targetGraphic = Face(row, item == inspected ? Selected : tint);
        if (item == inspected) { inspectedButton = button; inspectedTint = tint; }
        button.onClick.AddListener(() =>
        {
            if (!row || !row.gameObject.activeInHierarchy || (inspected == item && details)) return;
            if (!Owned(item, owner)) { Rebuild(); return; }
            if (inspectedButton) inspectedButton.targetGraphic.color = inspectedTint;
            inspected = item; inspectedPack = owner; inspectedButton = button; inspectedTint = tint;
            button.targetGraphic.color = Selected;
            ShowInspection();
        });
        var icon = PackItemPreview.Icon(item);
        if (icon) ItemIcon(row, icon);
        var name = Rect("ItemName", row); Stretch(name, icon ? 37 : 9, 0, 103);
        var label = Fit(Text(name, item.GetFinalName() + (loan ? " (loan)" : ""), 20));
        label.richText = true;
        var suffix = Rect("Suffix", row);
        suffix.anchorMin = new Vector2(1, 0); suffix.anchorMax = Vector2.one;
        suffix.offsetMin = new Vector2(-102, 0); suffix.offsetMax = new Vector2(-6, 0);
        var stats = Fit(Text(suffix, Native ? item.GetSuffixes(1) : $"{item.bulk:0.##}   {item.GetFinalValue()}g", 18), 12);
        stats.richText = Native; stats.alignment = TextAlignmentOptions.Right;
    }

    private static void ItemIcon(RectTransform parent, Sprite sprite)
    {
        var icon = Rect("Image", parent);
        icon.anchorMin = icon.anchorMax = new Vector2(0, .5f);
        icon.anchoredPosition = new Vector2(19, 0); icon.sizeDelta = new Vector2(27, 27);
        var image = Background(icon, Color.white, false);
        image.sprite = sprite; image.preserveAspect = true;
    }

    private static bool Owned(Item item, Inventory pack) => item != null && pack != null &&
        (pack == selected?.Pack || pack == Player.Instance.worldInventory.inventory) &&
        item.inventory == pack && pack.ContainsItem(item) && PackEntry.IsVisibleName(item.name);

    private static bool StillInPack() => Owned(inspected, inspectedPack);

    private static void ClearInspection()
    {
        if (details) Remove(details.gameObject);
        if (packs) { Stretch(packs); packs.gameObject.SetActive(true); }
        if (inspectedButton) inspectedButton.targetGraphic.color = inspectedTint;
        inspected = null; inspectedPack = null; inspectedButton = null; details = null;
    }

    private static void ShowInspection()
    {
        if (details) Remove(details.gameObject);
        details = Rect("Item details", body);
        Vertical(details, 1);
        var title = Rect("Item title", details); Size(title, 43); Frame(title);
        var name = Rect("Item name", title); Stretch(name, 6, 0, 6);
        var heading = Fit(Text(name, inspected.GetFinalName(), 20));
        heading.richText = true; heading.alignment = TextAlignmentOptions.Center;
        var info = Rect("Description frame", details); Frame(info);
        info.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
        var viewport = Rect("Item information", info); Stretch(viewport, 10, 6, 4, 6);
        var content = Scroll(viewport);
        var art = Rect("Item artwork", content);
        art.gameObject.AddComponent<PackItemPreview>().Show(inspected);
        var value = Line(content, Native ? inspected.GetSuffixes(1) : $"Bulk  {inspected.bulk:0.##}     Value  {inspected.GetFinalValue()} gold");
        value.richText = Native; value.alignment = TextAlignmentOptions.Center;
        var description = Text(Rect("Item description", content), inspected.GetFinalDescription(), 16);
        description.richText = true; description.enableWordWrapping = true;
        description.overflowMode = TextOverflowModes.Overflow;
        ItemActions(inspected, inspectedPack);
        Button(details, "Back to packs", ClearInspection);
        FitInspector();
    }

    private static void ItemActions(Item item, Inventory owner)
    {
        var p = selected;
        var wallet = Player.Instance.worldInventory.inventory;
        if (owner == wallet)
        {
            bool fits = p.Pack.CanAddItem(item);
            if (!fits) Notice(details, "No room in the follower’s pack.");
            LocalButton(details, "Give", () => Transfer(p, wallet, item, false), enabled: fits, chosen: true);
            if (!giftOnly) LocalButton(details, "Lend", () => Transfer(p, wallet, item, true), enabled: fits, chosen: true);
            return;
        }
        if (giftOnly || owner != p.Pack) return;
        var entry = p.Items.FirstOrDefault(e => e.Item == item);
        if (entry == null) return;
        bool Current() => !giftOnly && p.Items.Contains(entry) && entry.Item == item && Owned(item, p.Pack);
        if (item.GetEquipmentSlotType() != EquipmentSlotType.NotEquipable)
        {
            if (entry.Slot == 0)
                LocalButton(details, "Equip", () =>
                {
                    if (!Current() || entry.Slot != 0) return;
                    preview = entry; page = Page.Equipment;
                }, chosen: true);
            else
                LocalButton(details, "Unequip", () =>
                {
                    if (!Current() || entry.Slot == 0) return;
                    entry.Slot = 0; p.Pinned = true; p.Clamp();
                }, chosen: true);
        }
        if (entry.Loan)
            LocalButton(details, "Reclaim", () =>
            {
                if (Current() && entry.Loan && wallet == Player.Instance.worldInventory.inventory && item.TryMoveItemToInventory(wallet))
                { p.Items.Remove(entry); p.Clamp(); message = "Loan returned."; }
                else message = "The loan could not be returned.";
            }, chosen: true);
    }

    private static void Transfer(Companion p, Inventory wallet, Item item, bool loan)
    {
        if (wallet != Player.Instance.worldInventory.inventory || wallet == p.Pack || (giftOnly && loan) ||
            !Owned(item, wallet) || !p.Accept(item, loan))
        { message = "Transfer could not be completed."; return; }
        message = (loan ? "Lent " : "Gave ") + item.name + " to " + p.Name + ".";
        if (DialogBox.Instance.isOpen && NeuralNPC.currentActiveDialogNeuralNPC == p.Actor)
            p.Actor.QuietlyAddSystemDialog(Player.Instance.playerName + " " + message);
    }

    private static void FitInspector()
    {
        // On a narrow window give details their own page, preserving both pack scroll positions.
        bool sideBySide = panel.rect.width >= 1080;
        if (packs.gameObject.activeSelf != sideBySide) packs.gameObject.SetActive(sideBySide);
        packs.anchorMax = new Vector2(sideBySide ? .72f : 1f, 1);
        details.anchorMin = new Vector2(sideBySide ? .72f : 0, 0); details.anchorMax = Vector2.one;
        details.offsetMin = new Vector2(sideBySide ? 2 : 0, 0); details.offsetMax = Vector2.zero;
    }

    private static void Equipment()
    {
        var p = selected;
        var slots = Column(body, "Worn equipment", true);
        var stats = Column(body, "Equipment effects", false);
        var worn = Section(slots, "Equipped items");
        var effects = Section(stats, "Attributes");
        Stats proposed = null;
        var candidate = preview;
        if (candidate != null && p.Items.Contains(candidate) && Owned(candidate.Item, p.Pack))
        {
            var shadow = new Companion { Actor = p.Actor, Recruited = p.Recruited, SkillBonuses = p.SkillBonuses,
                Items = p.Items.Select(e => new PackEntry { Item = e.Item, Slot = e.Slot }).ToList() };
            if (shadow.Equip(shadow.Items[p.Items.IndexOf(candidate)], false))
            {
                proposed = Stats.Read(shadow);
                Notice(effects, "With " + candidate.Name);
                LocalButton(stats, "Equip " + candidate.Name, () =>
                {
                    if (candidate == preview && Owned(candidate.Item, p.Pack) && p.Equip(candidate, true))
                        page = Page.Inventory;
                    else message = "That item is no longer available.";
                    preview = null;
                }, chosen: true);
                Button(stats, "Cancel", () => { preview = null; page = Page.Inventory; Rebuild(); });
            }
            else Notice(effects, "This equipment slot is unavailable.");
        }
        DescribeStats(effects, Stats.Read(p), proposed);
        foreach (var slot in GearMods.Slots())
        {
            if (slot.Key == (int)EquipmentSlotType.Fur) continue;
            var entry = p.Items.FirstOrDefault(e => e.Slot == slot.Key && e.Visible);
            if (entry?.Item == null)
            {
                var empty = Line(worn, slot.Value + "    " + (entry?.Name ?? "—"), 35);
                empty.color = new Color(.76f, .79f, .85f); empty.margin = new Vector4(9, 0, 0, 0);
                continue;
            }
            var item = entry.Item;
            var button = Button(worn, slot.Value + "    " + item.name, () =>
            {
                if (p != selected || !Owned(item, p.Pack)) return;
                page = Page.Inventory; inspected = item; inspectedPack = p.Pack; Rebuild();
            }, chosen: true);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.Left;
            var icon = PackItemPreview.Icon(item);
            if (icon) { ItemIcon((RectTransform)button.transform, icon); label.margin = new Vector4(28, 0, 0, 0); }
        }
    }
    private static RectTransform Section(RectTransform parent, string title)
    {
        var heading = Line(parent, title, 36);
        heading.fontSize = 20; heading.alignment = TextAlignmentOptions.Center;
        var list = Rect(title, parent);
        list.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1;
        return Scroll(list, 1);
    }
    private static void DescribeStats(RectTransform parent, Stats current, Stats proposed)
    {
        var changes = proposed?.Attributes().ToDictionary(pair => pair.Label, pair => pair.Value);
        if (changes != null)
        {
            var heading = Line(parent, "Now       Preview", 23);
            heading.alignment = TextAlignmentOptions.Right;
            heading.margin = new Vector4(0, 0, 8, 0);
        }
        int index = 0;
        foreach (var pair in current.Attributes())
        {
            var line = Rect(pair.Label, parent); Size(line, 24);
            if (++index % 2 == 1) Background(line, new Color(0, 0, 0, .14f), false);
            var caption = Rect("Attribute", line); Stretch(caption, 9, 0, changes == null ? 87 : 149, 0);
            Fit(Text(caption, pair.Label, 17), 12);
            var value = Rect("Current", line); Stretch(value, 0, 0, changes == null ? 10 : 87, 0);
            Text(value, pair.Value, 17).alignment = TextAlignmentOptions.Right;
            if (changes == null) continue;
            var result = Rect("Preview", line); Stretch(result, 0, 0, 10, 0);
            var next = Text(result, changes[pair.Label], 17);
            next.alignment = TextAlignmentOptions.Right;
            if (next.text != pair.Value) next.color = Color.yellow;
            else next.color = new Color(.74f, .77f, .84f);
        }
    }
}
