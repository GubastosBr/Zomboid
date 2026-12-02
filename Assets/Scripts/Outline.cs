using System.Collections.Generic;
using UnityEngine;

// Coloque este componente em qualquer objeto (Item, Totem...) para ele ganhar um contorno.
// O contorno respeita paredes: se o objeto estiver escondido, o contorno também fica.
public class Outline : MonoBehaviour
{
    [SerializeField] private Color outlineColor = new Color(1f, 0.85f, 0.1f, 1f);
    [SerializeField, Range(0f, 0.1f)] private float outlineWidth = 0.02f;
    [Tooltip("Pulsar a espessura para chamar mais atenção")]
    [SerializeField] private bool pulse = true;

    private Material outlineMaterial;
    private readonly List<Renderer> renderers = new List<Renderer>();

    private void Awake()
    {
        Shader shader = Shader.Find("Custom/Outline");
        if (shader == null)
        {
            Debug.LogWarning("Shader Custom/Outline não encontrado.", this);
            enabled = false;
            return;
        }

        outlineMaterial = new Material(shader);
        ApplyProperties(outlineWidth);

        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (r.isPartOfStaticBatch)
            {
                Debug.LogWarning($"Outline: '{r.name}' está marcado como Static (static batching). " +
                                 "Desmarque 'Static' no topo do Inspector para o contorno funcionar.", r);
                continue;
            }
            renderers.Add(r);
        }
    }

    private void OnEnable() => SetOutline(true);
    private void OnDisable() => SetOutline(false);

    private void Update()
    {
        if (pulse)
            ApplyProperties(outlineWidth * (0.75f + 0.25f * Mathf.Sin(Time.time * 4f)));
    }

    private void OnValidate()
    {
        if (outlineMaterial != null) ApplyProperties(outlineWidth);
    }

    private void ApplyProperties(float width)
    {
        outlineMaterial.SetColor("_OutlineColor", outlineColor);
        outlineMaterial.SetFloat("_OutlineWidth", width);
    }

    private void SetOutline(bool on)
    {
        if (outlineMaterial == null) return;
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            var mats = new List<Material>(r.sharedMaterials);
            mats.RemoveAll(m => m == outlineMaterial);
            if (on) mats.Add(outlineMaterial);
            r.sharedMaterials = mats.ToArray();
        }
    }

    private void OnDestroy()
    {
        if (outlineMaterial != null) Destroy(outlineMaterial);
    }
}
