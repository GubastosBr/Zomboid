using System.IO;
using UnityEditor;
using UnityEngine;

// Menu: Tools > Gerar Ícones do Inventário
// Renderiza os prefabs 3D com fundo transparente e salva como Sprite em Assets/Sprites/Icons.
public static class IconGenerator
{
    private const int Size = 512;
    private const string OutDir = "Assets/Sprites/Icons";

    // (prefab, nome do arquivo, rotação do modelo) — ajuste a rotação se o ângulo não ficar bom
    private static readonly (string path, string name, Vector3 rot)[] Items =
    {
        ("Assets/MedicalPack/Prefabs/Medic pack/Metal Syringe 1/Metal Syringe 1 green.prefab", "Icon_Syringe_Green", new Vector3(0f, 90f, 45f)),
        ("Assets/MedicalPack/Prefabs/Medic pack/Medic pack 3.prefab", "Icon_Medkit", new Vector3(-20f, 150f, 0f)),
    };

    [MenuItem("Tools/Gerar Ícones do Inventário")]
    public static void Generate()
    {
        Directory.CreateDirectory(OutDir);
        foreach (var item in Items)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(item.path);
            if (prefab == null) { Debug.LogWarning("Prefab não encontrado: " + item.path); continue; }
            string file = $"{OutDir}/{item.name}.png";
            File.WriteAllBytes(file, Render(prefab, item.rot).EncodeToPNG());
            AssetDatabase.ImportAsset(file);
            var imp = (TextureImporter)AssetImporter.GetAtPath(file);
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
            Debug.Log("Ícone gerado: " + file);
        }
    }

    private static Texture2D Render(GameObject prefab, Vector3 rot)
    {
        var pru = new PreviewRenderUtility();
        try
        {
            var cam = pru.camera;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.fieldOfView = 25f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;
            pru.ambientColor = new Color(0.45f, 0.45f, 0.45f);
            pru.lights[0].intensity = 1.3f;
            pru.lights[0].transform.rotation = Quaternion.Euler(40f, 30f, 0f);
            pru.lights[1].intensity = 0.6f;
            pru.lights[1].transform.rotation = Quaternion.Euler(-20f, -150f, 0f);

            var go = pru.InstantiatePrefabInScene(prefab);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(rot));
            foreach (var o in go.GetComponentsInChildren<Outline>(true)) o.enabled = false;

            // Enquadra o objeto
            var rends = go.GetComponentsInChildren<Renderer>();
            Bounds b = rends[0].bounds;
            foreach (var r in rends) b.Encapsulate(r.bounds);
            float radius = b.extents.magnitude;
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            cam.transform.rotation = Quaternion.identity;
            cam.transform.position = b.center - Vector3.forward * dist;

            pru.BeginStaticPreview(new Rect(0, 0, Size, Size));
            pru.Render(true);
            var prev = RenderTexture.active;
            RenderTexture.active = cam.targetTexture;
            var tex = new Texture2D(cam.targetTexture.width, cam.targetTexture.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            pru.EndStaticPreview();
            return tex;
        }
        finally { pru.Cleanup(); }
    }
}
