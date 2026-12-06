using System.IO;
using UnityEditor;
using UnityEngine;

// Menu: Tools > Gerar Ícones do Inventário
// Renderiza os prefabs 3D com fundo transparente e salva como Sprite em Assets/Sprites/Icons.
public static class IconGenerator
{
    private const int Size = 512;
    private const string OutDir = "Assets/Sprites/Icons";

    // (prefab, nome do arquivo, rotação do modelo, virar para a marcação verde?)
    // Se "faceGreen" for true, o gerador gira o objeto no próprio eixo comprido
    // e escolhe o ângulo em que a marcação verde fica mais visível.
    private static readonly (string path, string name, Vector3 rot, bool faceGreen)[] Items =
    {
        ("Assets/MedicalPack/Prefabs/Medic pack/Metal Syringe 1/Metal Syringe 1 green.prefab", "Icon_Syringe_Green", new Vector3(0f, 90f, 45f), true),
        ("Assets/MedicalPack/Prefabs/Medic pack/Medic pack 3.prefab", "Icon_Medkit", new Vector3(-20f, 150f, 0f), false),
    };

    [MenuItem("Tools/Gerar Ícones do Inventário")]
    public static void Generate()
    {
        Directory.CreateDirectory(OutDir);
        foreach (var item in Items)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(item.path);
            if (prefab == null) { Debug.LogWarning("Prefab não encontrado: " + item.path); continue; }

            Texture2D tex = item.faceGreen ? RenderFacingGreen(prefab, item.rot) : Render(prefab, item.rot, 0f);

            string file = $"{OutDir}/{item.name}.png";
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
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

    // Testa várias rotações em volta do eixo comprido e fica com a que mostra mais verde.
    private static Texture2D RenderFacingGreen(GameObject prefab, Vector3 rot)
    {
        Texture2D best = null;
        int bestScore = -1;
        float bestAngle = 0f;

        for (float angle = 0f; angle < 360f; angle += 15f)
        {
            Texture2D tex = Render(prefab, rot, angle);
            int score = CountGreenPixels(tex);
            if (score > bestScore)
            {
                if (best != null) Object.DestroyImmediate(best);
                best = tex;
                bestScore = score;
                bestAngle = angle;
            }
            else
            {
                Object.DestroyImmediate(tex);
            }
        }

        Debug.Log($"{prefab.name}: melhor ângulo no eixo = {bestAngle}° ({bestScore} pixels verdes)");
        return best;
    }

    private static int CountGreenPixels(Texture2D tex)
    {
        int count = 0;
        foreach (Color32 c in tex.GetPixels32())
        {
            if (c.a > 0 && c.g > 80 && c.g > c.r + 40 && c.g > c.b + 40) count++;
        }
        return count;
    }

    private static Texture2D Render(GameObject prefab, Vector3 rot, float spinAngle)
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

            var rends = go.GetComponentsInChildren<Renderer>();

            // Gira o objeto em volta do próprio eixo mais comprido (o "tubo" da seringa).
            if (spinAngle != 0f)
            {
                Bounds rb = GetBounds(rends);
                Vector3 e = rb.extents;
                Vector3 axis = (e.x >= e.y && e.x >= e.z) ? Vector3.right : (e.y >= e.z ? Vector3.up : Vector3.forward);
                go.transform.RotateAround(rb.center, axis, spinAngle);
            }

            // Enquadra o objeto
            Bounds b = GetBounds(rends);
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

    private static Bounds GetBounds(Renderer[] rends)
    {
        Bounds b = rends[0].bounds;
        foreach (var r in rends) b.Encapsulate(r.bounds);
        return b;
    }
}
