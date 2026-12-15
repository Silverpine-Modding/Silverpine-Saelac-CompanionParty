using System;
using System.IO;
using System.Linq;
using UnityEngine;
using BepInEx;
using Object = UnityEngine.Object;

namespace CompanionParty.Checks;

public sealed partial class Checks
{
    private static bool Probe => Environment.GetEnvironmentVariable("PARTY_VIEW") == "1";
    private static void Snapshot(string name, Component subject)
    {
        if (!Probe) return;
        var canvas = subject.GetComponentInParent<Canvas>().rootCanvas;
        string path = Path.Combine(Paths.GameRootPath, "..", "party-" + name);
        // The disposable player runs in batch mode. Capture just this UI canvas
        // on an isolated layer, restoring its original host before the next input.
        var camera = new GameObject("Temporary capture").AddComponent<Camera>();
        var rt = new RenderTexture(Screen.width, Screen.height, 24);
        var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        var nodes = canvas.GetComponentsInChildren<Transform>(true);
        var layers = nodes.Select(n => n.gameObject.layer).ToArray();
        var mode = canvas.renderMode;
        var old = canvas.worldCamera;
        var distance = canvas.planeDistance;
        try
        {
            foreach (var node in nodes) node.gameObject.layer = 30;
            camera.cullingMask = 1 << 30;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.29f, .32f, .22f);
            camera.targetTexture = rt;
            camera.transform.position = new Vector3(0, 0, -2000);
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 8;
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(path + ".png", image.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            canvas.renderMode = mode;
            canvas.worldCamera = old;
            canvas.planeDistance = distance;
            for (int i = 0; i < nodes.Length; i++)
                if (nodes[i]) nodes[i].gameObject.layer = layers[i];
            camera.targetTexture = null;
            rt.Release();
            Object.Destroy(rt); Object.Destroy(image); Object.Destroy(camera.gameObject);
        }
    }
}
