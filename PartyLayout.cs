using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CompanionParty;

internal static class PartyLayout
{
    // Borrow the current scene's graphics only. Cloning a menu also copies its
    // listeners, selection state and references into Silverpine's inventory.
    private static InventoryUI source;
    private static Sprite fieldSprite, control, border;
    private static TMP_FontAsset font;
    private static Material material;
    internal static bool Native => control && fieldSprite;
    internal static Color Control => control ? Color.white : new Color(.34f, .39f, .49f);
    internal static Color Equipped => control ? Color.yellow : new Color(.55f, .46f, .08f);
    internal static Color Selected => control ? Color.red : new Color(.56f, .09f, .08f);
    internal static void UseInventoryStyle()
    {
        var ui = InventoryUI.Instance;
        if (ui && ui == source && Native) return;
        source = ui;
        fieldSprite = control = border = null; font = null; material = null;
        if (!ui) return;
        var title = Fields.Read<TextMeshProUGUI>(ui, "nameTextMesh");
        var prefab = Fields.Read<GameObject>(ui, "ItemFieldPrefab");
        var bulk = Fields.Read<Slider>(ui, "bulkBar");
        if (title)
        {
            font = title.font; material = title.fontSharedMaterial;
            fieldSprite = title.transform.parent.GetComponent<Image>()?.sprite;
        }
        if (prefab) control = prefab.GetComponent<Image>()?.sprite;
        if (bulk) border = bulk.transform.Find("Foreground")?.GetComponent<Image>()?.sprite;
    }

    internal static RectTransform Rect(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }
    internal static void Stretch(RectTransform r, float left = 0, float top = 0, float right = 0, float bottom = 0)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(left, bottom); r.offsetMax = new Vector2(-right, -top);
    }
    internal static Image Background(RectTransform r, Color color, bool raycast = true)
    {
        var image = r.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = raycast;
        return image;
    }
    private static Image Skin(Image image, Sprite sprite, Image.Type type = Image.Type.Sliced)
    {
        if (sprite) { image.sprite = sprite; image.type = type; }
        return image;
    }
    internal static Image Frame(RectTransform r, bool raycast = false) =>
        Skin(Background(r, fieldSprite ? Color.white : new Color(.18f, .2f, .25f), raycast), fieldSprite, Image.Type.Tiled);
    internal static Image Face(RectTransform r, Color tint, bool raycast = true) =>
        Skin(Background(r, tint, raycast), control);
    internal static Image Meter(RectTransform r, Color color)
    {
        var track = Rect("Track", r); Stretch(track, 3, 3, 3, 3);
        Background(track, Color.black, false);
        var fill = Rect("Fill", track); Stretch(fill);
        var image = Face(fill, color, false);
        if (border)
        {
            var edge = Rect("Foreground", r); Stretch(edge);
            Skin(Background(edge, Color.white, false), border);
        }
        return image;
    }
    internal static void Size(RectTransform r, float height, float width = -1)
    {
        var e = r.gameObject.AddComponent<LayoutElement>(); e.minHeight = e.preferredHeight = height;
        if (width >= 0) e.minWidth = e.preferredWidth = width;
        else e.flexibleWidth = 1;
    }
    internal static TextMeshProUGUI Text(RectTransform r, string caption, float size = 17)
    {
        var label = r.gameObject.AddComponent<TextMeshProUGUI>();
        if (font) { label.font = font; if (material) label.fontSharedMaterial = material; }
        label.text = caption; label.fontSize = size; label.color = Color.white;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.enableWordWrapping = false; label.overflowMode = TextOverflowModes.Ellipsis;
        label.richText = false; label.raycastTarget = false;
        return label;
    }
    internal static TextMeshProUGUI Line(Transform parent, string caption, float height = 28)
    {
        var r = Rect(caption, parent); Size(r, height); return Text(r, caption);
    }
    internal static TextMeshProUGUI Fit(TextMeshProUGUI label, float min = 14)
    {
        label.fontSizeMax = label.fontSize; label.fontSizeMin = min; label.enableAutoSizing = true;
        return label;
    }
    internal static Button Button(Transform parent, string caption, Action click, float width = -1, bool chosen = false)
    {
        var r = Rect(caption, parent); Size(r, 36, width);
        var bg = Face(r, chosen ? Control : Control * new Color(.59f, .61f, .67f, 1));
        var button = r.gameObject.AddComponent<Button>(); button.targetGraphic = bg;
        button.onClick.AddListener(() => click());
        var label = Rect("Label", r); Stretch(label, 9, 0, 9, 0);
        Fit(Text(label, caption, 19)).alignment = TextAlignmentOptions.Center;
        return button;
    }
    internal static void Vertical(RectTransform r, int gap = 5)
    {
        var layout = r.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = gap; layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
    }
    internal static RectTransform Row(Transform parent, float height = 36)
    {
        var r = Rect("Row", parent); Size(r, height);
        var layout = r.gameObject.AddComponent<HorizontalLayoutGroup>(); layout.spacing = 6;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.MiddleLeft;
        return r;
    }
    internal static RectTransform Scroll(RectTransform area, int gap = 4, bool pack = false)
    {
        Background(area, Color.clear);
        var scroll = area.gameObject.AddComponent<ScrollRect>();
        var viewport = Rect("Viewport", area); Stretch(viewport, 0, 0, 16);
        viewport.gameObject.AddComponent<RectMask2D>();
        var rail = Rect("Scrollbar Vertical", area);
        rail.anchorMin = new Vector2(1, 0); rail.anchorMax = Vector2.one;
        rail.offsetMin = new Vector2(-16, 0); rail.offsetMax = Vector2.zero;
        Frame(rail, true).type = Image.Type.Sliced;
        var bar = rail.gameObject.AddComponent<Scrollbar>();
        var slide = Rect("Sliding Area", rail); Stretch(slide, 0, 8, 0, 8);
        var handle = Rect("Handle", slide); Stretch(handle, 0, -8, 0, -8);
        bar.targetGraphic = Face(handle, Control); bar.handleRect = handle;
        bar.direction = Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = bar;
        // Keep both packs equally wide even when only one of them overflows.
        scroll.verticalScrollbarVisibility = pack ? ScrollRect.ScrollbarVisibility.Permanent :
            ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
        var content = Rect("Rows", viewport);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1); content.sizeDelta = Vector2.zero;
        Vertical(content, gap);
        var fit = content.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 28;
        return content;
    }
    internal static void Remove(GameObject go)
    {
        if (!go) return;
        go.SetActive(false); UnityEngine.Object.Destroy(go);
    }
}
