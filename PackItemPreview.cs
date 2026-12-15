using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using GLTFast;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CompanionParty;

// A conversation can stay open while the native inventory (and its spinning camera) is closed.
internal sealed class PackItemPreview : MonoBehaviour
{
    private static readonly MethodInfo ResourceName = AccessTools.Method(typeof(SpinningItemManager), "GetResourceName");
    private static readonly MethodInfo ModelName = AccessTools.Method(typeof(SpinningItemManager), "GetModelResourceName");
    private readonly List<Object> temporary = new();
    private RectTransform picture;
    private LayoutElement space;
    private GameObject stage, model;
    private Camera camera;
    private RawImage modelView;
    private RenderTexture texture;
    private GltfImport import;
    private float lastRender;

    internal void Show(Item item)
    {
        space = gameObject.AddComponent<LayoutElement>();
        picture = PartyLayout.Rect("Preview", transform);
        picture.anchorMin = picture.anchorMax = new Vector2(.5f, .5f);
        picture.sizeDelta = new Vector2(128, 128);
        if (string.IsNullOrWhiteSpace(item.spriteName)) { ShowIcon(item); return; }
        try
        {
            var source = GearMods.PreviewSource(item);
            var path = GearMods.PreviewModel(source.spriteName, out var rotation, out float zoom);
            if (path != null)
            {
                ShowIcon(item);
                _ = LoadCustomModel(path, rotation, zoom);
            }
            else if (!ShowNativeModel(item, source)) ShowIcon(item);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Item preview for {item.name}: {ex.GetBaseException().Message}");
            ShowIcon(item);
        }
    }

    internal static Sprite Icon(Item item)
    {
        try
        {
            if (item.TryGetItemComponent<ISpriteProvider>(out var provider)) return provider.Sprite;
            if (string.IsNullOrWhiteSpace(item.spriteName)) return null;
            if (item.spriteName.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)) return item.Sprite;
            // An uncached Item.Sprite can reconfigure the game's spinning camera
            // and render eight angles for one row. Only borrow finished previews.
            var spinner = SpinningItemManager.Instance;
            if (spinner && ResourceName != null)
            {
                var cache = Fields.Read<Dictionary<string, Sprite>>(spinner, "bestSpriteCache");
                if (cache?.Count > 0 && ResourceName.Invoke(spinner, new object[] { item }) is string key &&
                    cache.TryGetValue(key, out var sprite) && sprite) return sprite;
            }
            return Resources.Load<Sprite>("Sprites/Item/" + item.spriteName);
        }
        catch (Exception ex) { Plugin.Log.LogDebug($"Item icon for {item.name}: {ex.GetBaseException().Message}"); return null; }
    }

    private void ShowIcon(Item item)
    {
        var sprite = Icon(item);
        if (sprite)
        {
            var image = picture.gameObject.AddComponent<Image>();
            image.sprite = sprite; image.preserveAspect = true; image.raycastTarget = false;
            space.preferredHeight = 128;
        }
    }

    private bool ShowNativeModel(Item item, Item source)
    {
        var spinner = SpinningItemManager.Instance;
        if (!spinner || !spinner.Has3DModel(source)) return false;
        string key = (string)ResourceName.Invoke(spinner, new object[] { source });
        string meshKey = (string)ModelName.Invoke(spinner, new object[] { key });
        var mesh = Resources.Load<Mesh>("Meshes/model_" + meshKey);
        var skin = Resources.Load<Texture2D>("Meshes/texture_" + key);
        var basis = Resources.Load<Material>("Meshes/material_base");
        if (!mesh || !skin || !basis) return false;
        CreateStage();
        var meshObject = Child("Item mesh", model);
        var material = new Material(basis) { mainTexture = skin };
        temporary.Add(material);
        meshObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        meshObject.AddComponent<MeshRenderer>().sharedMaterial = material;
        foreach (var handler in item.GetItemComponents<ISpinningItemModificationHandler>())
            handler.ModifySpinningItem(item, meshObject, temporary);
        Frame(meshObject, new Vector3(12, 25, 0), 1f);
        return true;
    }

    private async Task LoadCustomModel(string path, Vector3 rotation, float zoom)
    {
        var loaded = new GltfImport();
        GameObject scene = null;
        try
        {
            if (!await loaded.Load(path) || !this || !gameObject.activeInHierarchy) return;
            // The importer may yield while building the hierarchy. Keep it private until it is ready.
            scene = new GameObject("Custom item mesh");
            scene.SetActive(false);
            if (!await loaded.InstantiateMainSceneAsync(scene.transform) || !this || !gameObject.activeInHierarchy) return;
            var renderers = scene.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            foreach (var renderer in renderers) renderer.enabled = true;
            GearMods.ApplyPreviewMaterials(loaded, renderers, temporary);
            CreateStage();
            scene.transform.SetParent(model.transform, false);
            scene.SetActive(true);
            Frame(scene, rotation, zoom);
            import = loaded; loaded = null; scene = null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Custom item preview for {path}: {ex.GetBaseException().Message}"); }
        finally
        {
            if (scene) Destroy(scene);
            loaded?.Dispose();
        }
    }

    private static GameObject Child(string name, GameObject parent)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent.transform, false);
        return child;
    }

    private void CreateStage()
    {
        stage = new GameObject("Party item preview stage");
        stage.transform.position = new Vector3(640, 640, 640);
        model = Child("Turntable", stage);
        camera = Child("Preview camera", stage).AddComponent<Camera>();
        camera.enabled = false; camera.orthographic = true; camera.orthographicSize = .75f;
        camera.transform.localPosition = new Vector3(0, 0, 3);
        camera.transform.localRotation = Quaternion.Euler(0, 180, 0);
        camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.clear;
        camera.nearClipPlane = .1f; camera.farClipPlane = 6;
        camera.cullingMask = LayerMask.GetMask("UI");
        AddLight(new Vector3(2, 3, 3), 2.2f);
        AddLight(new Vector3(-2, -1, 2), 1f);
    }

    private void AddLight(Vector3 position, float intensity)
    {
        var light = Child("Preview light", stage).AddComponent<Light>();
        light.transform.localPosition = position; light.type = LightType.Point;
        light.range = 8; light.intensity = intensity; light.cullingMask = camera.cullingMask;
    }

    private void Frame(GameObject mesh, Vector3 rotation, float zoom)
    {
        var renderers = mesh.GetComponentsInChildren<Renderer>();
        var bounds = renderers[0].bounds;
        foreach (var renderer in renderers)
            if (!(renderer is ParticleSystemRenderer)) bounds.Encapsulate(renderer.bounds);
        float size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (size <= .0001f) throw new InvalidOperationException("The item model has empty bounds.");
        mesh.transform.position -= bounds.center - model.transform.position;
        model.transform.localScale = Vector3.one * (Mathf.Clamp(zoom, .1f, 10f) / size);
        model.transform.localRotation = Quaternion.Euler(rotation);
        foreach (var child in model.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = LayerMask.NameToLayer("UI");
        texture = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point };
        texture.Create(); camera.targetTexture = texture;
        camera.Render();
        lastRender = Time.unscaledTime;
        var icon = picture.GetComponent<Image>();
        if (icon) icon.enabled = false;
        var view = PartyLayout.Rect("Item model", picture);
        PartyLayout.Stretch(view);
        modelView = view.gameObject.AddComponent<RawImage>();
        modelView.texture = texture; modelView.raycastTarget = false;
        space.preferredHeight = 128;
    }

    private void LateUpdate()
    {
        float elapsed = Time.unscaledTime - lastRender;
        if (!texture || elapsed < .05f || !modelView || modelView.canvasRenderer.cull) return;
        model.transform.Rotate(Vector3.up, 40f * elapsed, Space.World);
        lastRender = Time.unscaledTime;
        camera.Render();
    }

    private void OnDisable() { if (stage) stage.SetActive(false); }
    private void OnEnable() { if (stage) stage.SetActive(true); }
    private void OnDestroy()
    {
        if (camera) camera.targetTexture = null;
        if (stage) Destroy(stage);
        foreach (var value in temporary)
            if (value && !(value is GameObject go && stage && go.transform.IsChildOf(stage.transform))) Destroy(value);
        if (texture) { texture.Release(); Destroy(texture); }
        import?.Dispose();
    }
}
