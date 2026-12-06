using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Cutscene de abertura da cena "Game".
//
// Como usar: na cena Game, crie um GameObject vazio (ex: "Intro Cutscene") e adicione este
// componente. Ela toca sozinha ao dar Play. Para desligar, desative o objeto.
//
// Roteiro:
//   1. Plano aéreo descendo sobre a cidade  -> "A CIDADE CAIU"
//   2. Horda de zumbis vindo na direção da câmera, close em um deles mirando -> tiro / corte seco
//   3. Câmera percorrendo o começo do caminho, sempre pelo centro da rua
//   4. A seringa (OBJETIVO 01)
//   5. O medkit (OBJETIVO 02, apertar E)
//   6. Escurece -> "SOBREVIVA." no escuro -> clareia já no jogo
//
// Segure ESPAÇO (ou aperte ESC) para pular.
public class IntroCutscene : MonoBehaviour
{
    [Header("Geral")]
    [Tooltip("Se ligado, a cutscene só toca a primeira vez (não repete quando volta da tela de derrota).")]
    [SerializeField] private bool playOnlyOncePerSession = true;
    [SerializeField] private KeyCode skipKey = KeyCode.Space;
    [SerializeField] private float holdToSkip = 0.8f;

    [Header("Textos")]
    [SerializeField] private string titleCity = "A CIDADE CAIU";
    [SerializeField] private string subCity = "Em poucos dias, as ruas foram tomadas pelos mortos.";
    [SerializeField] private string subZombies1 = "Mas esses não são zumbis comuns...";
    [SerializeField] private string subZombies2 = "Eles <b>atiram</b>. E vão fazer de tudo pra te impedir.";
    [SerializeField] private string subStreet = "Atravesse a cidade. Fique longe da mira deles.";
    [SerializeField] private string titleCure = "A CURA";
    [SerializeField] private string subCure = "Encontre a seringa.";
    [SerializeField] private string titleMedkit = "O MEDKIT";
    [SerializeField] private string subMedkit = "Leve a cura até ele e aperte <color=#FFD23F><b>[ E ]</b></color>";
    [SerializeField] private string titleFinal = "SOBREVIVA.";

    [Header("Câmera")]
    [Tooltip("Quantos metros do caminho a câmera percorre pela rua.")]
    [SerializeField] private float streetDriveLength = 60f;
    [Tooltip("Altura da câmera no passeio pela rua (alta o bastante para passar por cima de barreiras e carros).")]
    [SerializeField] private float streetCamHeight = 3f;
    [Tooltip("Intensidade do balanço de 'câmera na mão'.")]
    [SerializeField] private float handheld = 0.6f;

    [Header("Áudio")]
    [Tooltip("Som de tiro dos zumbis. Se vazio, usa o mesmo som que os zumbis já usam no jogo.")]
    [SerializeField] private AudioClip zombieShotClip;
    [SerializeField, Range(0f, 1f)] private float zombieShotVolume = 0.7f;

    private static readonly Color Red = new Color(0.86f, 0.15f, 0.2f);
    private static readonly Color Green = new Color(0.3f, 1f, 0.55f);
    private static readonly Color Gold = new Color(1f, 0.82f, 0.25f);

    // ---------------------------------------------------------------- sessão

    private static bool played;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        played = false;
    }

    // ---------------------------------------------------------------- estado

    private Camera mainCam;
    private Camera cam;
    private Transform player;
    private Behaviour brain;

    private readonly List<Behaviour> disabledBehaviours = new List<Behaviour>();
    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    private readonly List<GameObject> transientObjects = new List<GameObject>();
    private readonly HashSet<Collider> ignoredColliders = new HashSet<Collider>();

    private struct EnemySnapshot
    {
        public Enemy enemy;
        public NavMeshAgent agent;
        public Animator animator;
        public Vector3 position;
        public Quaternion rotation;
        public float speed;
    }
    private readonly List<EnemySnapshot> enemies = new List<EnemySnapshot>();

    // UI
    private GameObject uiRoot;
    private Image fade, flash, barTop, barBottom, titleLine, skipFill;
    private TextMeshProUGUI titleText, kickerText, subText, skipText;
    private RectTransform titleRoot;
    private Coroutine titleCo, subCo;

    // Pós-processamento
    private GameObject volumeGO;
    private Volume volume;
    private VolumeProfile profile;
    private DepthOfField dof;
    private ChromaticAberration chroma;
    private Vector3? dofTarget;

    // Áudio
    private AudioSource sfx;

    // Câmera
    private float safeSmooth = -1f;
    private float shake;
    private List<Vector3> street;
    private const float StreetStep = 2f;
    private float driveLimit = float.MaxValue;

    private float skipHold;
    private bool finishing;
    private bool restored;

    // ---------------------------------------------------------------- ciclo de vida

    private void Start()
    {
        if (playOnlyOncePerSession && played) { Destroy(this); return; }

        mainCam = Camera.main;
        PlayerMovement pm = FindObjectOfType<PlayerMovement>();
        if (mainCam == null || pm == null) { Destroy(this); return; }

        played = true;
        player = pm.transform;

        Freeze();
        BuildCamera();
        BuildUI();
        BuildVolume();
        BuildAudio();

        StartCoroutine(Run());
    }

    private void Update()
    {
        if (finishing || uiRoot == null) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Skip();
            return;
        }

        skipHold = Input.GetKey(skipKey) ? skipHold + Time.unscaledDeltaTime : Mathf.Max(0f, skipHold - Time.unscaledDeltaTime * 2f);
        skipFill.rectTransform.localScale = new Vector3(Mathf.Clamp01(skipHold / holdToSkip), 1f, 1f);
        if (skipHold >= holdToSkip) Skip();
    }

    private void Skip()
    {
        finishing = true;
        StopAllCoroutines();
        StartCoroutine(SkipRoutine());
    }

    private IEnumerator SkipRoutine()
    {
        yield return FadeTo(fade, 1f, 0.35f);
        yield return EndToGameplay();
    }

    // ---------------------------------------------------------------- roteiro

    private IEnumerator Run()
    {
        SetAlpha(fade, 1f);
        yield return null;

        street = BuildStreetPath();

        Transform syringe = FindSyringe();
        Totem medkit = FindObjectOfType<Totem>();

        // 1. Plano aéreo sobre a cidade
        StartCoroutine(Bars(130f, 1.4f));
        StartCoroutine(FadeTo(fade, 0f, 2f));
        Later(1.1f, () => ShowTitle(null, titleCity, Red, 2.6f));
        Later(3.4f, () => ShowSub(subCity, 1.6f));
        yield return EstablishingShot(6.5f);

        // 2. Zumbis
        if (PickHorde(out List<EnemySnapshot> horde, out Vector3 center))
        {
            yield return DipToBlack();
            yield return HordeShots(horde, center);
        }

        // 3. Pela rua
        yield return DipToBlack();
        ShowSub(subStreet, 4f);
        yield return StreetDrive(7.5f);

        // 4. A seringa
        if (syringe != null)
        {
            yield return DipToBlack();
            Later(0.5f, () => ShowTitle("OBJETIVO 01", titleCure, Green, 2.4f));
            Later(2.4f, () => ShowSub(subCure, 2.2f));
            yield return ObjectReveal(syringe, Green, 6f);
        }

        // 5. O medkit
        if (medkit != null)
        {
            yield return DipToBlack();
            Later(0.5f, () => ShowTitle("OBJETIVO 02", titleMedkit, Gold, 2.4f));
            Later(2.4f, () => ShowSub(subMedkit, 2.4f));
            yield return ObjectReveal(medkit.transform, Gold, 6f);
        }

        // 6. Escurece devagar, "SOBREVIVA." no escuro e, quando clareia, já é o jogo
        finishing = true;
        if (subCo != null) StopCoroutine(subCo);
        StartCoroutine(FadeText(subText, 0f, 0.8f));
        yield return FadeTo(fade, 1f, 1.4f);
        titleRoot.SetAsLastSibling(); // título por cima da tela preta
        ShowTitle(null, titleFinal, Red, 1.3f);
        yield return new WaitForSeconds(2.6f);
        yield return EndToGameplay();
    }

    // ---------------------------------------------------------------- planos

    private IEnumerator EstablishingShot(float dur)
    {
        // A câmera fica SEMPRE em cima do centro da rua, bem alta, olhando PARA FRENTE ao longo dela
        // (mostra o caminho e a cidade), e vai descendo enquanto avança.
        float total = StreetLength();
        float camFrom = 0f;
        float camTo = Mathf.Min(22f, total * 0.3f);

        yield return Shot(dur, t =>
        {
            float e = EaseInOut(t);
            float s = Mathf.Lerp(camFrom, camTo, e);
            Vector3 pos = StreetPoint(s) + Vector3.up * Mathf.Lerp(42f, 15f, e);
            Vector3 look = StreetPoint(s + Mathf.Lerp(45f, 55f, e)) + Vector3.up * Mathf.Lerp(0f, 5f, e);
            return (pos, look, Mathf.Lerp(-4f, 0f, e));
        }, 58f, 50f, safetyFocus: t => StreetPoint(Mathf.Lerp(camFrom, camTo, EaseInOut(t))) + Vector3.up * 2f);
    }

    // Posição da cabeça ao vivo (o zumbi anda curvado, então a cabeça fica bem abaixo da altura "de pé")
    private readonly Dictionary<Transform, Transform> headCache = new Dictionary<Transform, Transform>();

    private Vector3 HeadPoint(Transform root, float height)
    {
        if (!headCache.TryGetValue(root, out Transform head))
        {
            head = null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>())
            {
                if (t.name == "Head" || t.name.EndsWith(":Head") || t.name == "head") { head = t; break; }
            }
            headCache[root] = head;
        }
        return head != null ? head.position : root.position + Vector3.up * height * 0.5f;
    }

    // Altura real do zumbi (os prefabs são escalados: ~7 m)
    private static float ZombieHeight(EnemySnapshot z)
    {
        // O modelo visível manda (o agente da NavMesh é bem mais alto que o desenho)
        float fromBounds = GetBounds(z.enemy.transform).size.y;
        if (fromBounds > 0.8f && fromBounds < 20f) return fromBounds;
        float fromAgent = z.agent != null ? z.agent.height * z.enemy.transform.lossyScale.y : 0f;
        return fromAgent > 0.5f ? fromAgent : 1.8f;
    }

    private IEnumerator HordeShots(List<EnemySnapshot> horde, Vector3 center)
    {
        float zH = ZombieHeight(horde[0]);
        Vector3 eye = center + Vector3.up * zH * 0.5f;
        Vector3 open = OpenDirection(eye, 60f, out float clearance);

        // A câmera fica à frente de TODA a horda (nenhum zumbi passa por cima dela)
        float maxProj = 0f;
        foreach (EnemySnapshot z in horde) maxProj = Mathf.Max(maxProj, Vector3.Dot(Flat3(z.position - center), open));
        float camDist = Mathf.Clamp(maxProj + zH * 1.6f, zH * 2f, Mathf.Max(zH * 2f, clearance - 2f));
        Vector3 side = Vector3.Cross(Vector3.up, open);

        // Afasta a câmera de prédios laterais: centraliza no espaço livre ao lado dela
        Vector3 camBase = center + open * camDist + Vector3.up * 2f;
        float lc = RayDistance(camBase, -side, 15f);
        float rc = RayDistance(camBase, side, 15f);
        float lateral = Mathf.Clamp((rc - lc) * 0.5f, -8f, 8f);
        float sway = Mathf.Min(zH * 0.25f, Mathf.Max(0f, Mathf.Min(lc + lateral, rc - lateral) - 2f));

        // Eles param bem antes de chegar na câmera
        Vector3 walkTarget = center + open * Mathf.Max(0f, camDist - zH * 2.6f);

        // Metade da horda anda em direção à câmera, a outra metade para e atira
        List<Transform> shooters = new List<Transform>();
        for (int i = 0; i < horde.Count; i++)
        {
            EnemySnapshot z = horde[i];
            bool shoots = i % 2 == 1 || horde.Count == 1;
            if (shoots)
            {
                shooters.Add(z.enemy.transform);
                SetAnim(z.animator, false, true);
                continue;
            }
            if (z.agent == null || !z.agent.isOnNavMesh) continue;
            z.agent.speed = 1.3f;
            z.agent.isStopped = false;
            z.agent.SetDestination(walkTarget);
            SetAnim(z.animator, true, false);
        }

        ShowSub(subZombies1, 1.4f);

        // 2a. Plano baixo (contra-plongée), dolly lento na direção da horda, com tiros
        float nextFire = 0.6f;
        float elapsed = 0f;
        yield return Shot(4f, t =>
        {
            elapsed += Time.deltaTime;
            foreach (Transform s in shooters) FaceCamera(s, 4f);
            if (shooters.Count > 0 && elapsed >= nextFire)
            {
                nextFire = elapsed + UnityEngine.Random.Range(0.25f, 0.7f);
                Transform s = shooters[UnityEngine.Random.Range(0, shooters.Count)];
                ZombieShot(s, 0.75f);
                shake = Mathf.Max(shake, 0.25f);
            }

            float e = EaseInOut(t);
            Vector3 pos = center + open * Mathf.Lerp(camDist, camDist * 0.85f, e)
                        + side * (lateral + Mathf.Lerp(-sway, sway, e))
                        + Vector3.up * Mathf.Lerp(zH * 0.12f, zH * 0.2f, e);
            Vector3 look = center + Vector3.up * Mathf.Lerp(zH * 0.75f, zH * 0.6f, e);
            return (pos, look, Mathf.Lerp(2f, -1f, e));
        }, 52f, 44f);

        // 2b. "Push-in" com zoom no MESMO eixo do plano anterior (que já está livre de paredes):
        //     o zumbi mais no centro do quadro para, vira pra câmera e dá uma rajada.
        Vector3 camStart = cam.transform.position;
        Vector3 look0 = center + Vector3.up * zH * 0.6f;
        Vector3 viewDir = Flat(look0 - camStart);

        // Todos param e atiram (ninguém atravessa na frente da câmera)
        foreach (EnemySnapshot z in horde)
        {
            if (z.agent != null && z.agent.isOnNavMesh) { z.agent.isStopped = true; z.agent.velocity = Vector3.zero; }
            SetAnim(z.animator, false, true);
            if (!shooters.Contains(z.enemy.transform)) shooters.Add(z.enemy.transform);
        }

        // O mais PRÓXIMO dentro do quadro: nenhum outro zumbi pode ficar na frente dele
        EnemySnapshot featured = horde[0];
        float bestScore = float.MaxValue;
        foreach (EnemySnapshot z in horde)
        {
            Vector3 to = z.enemy.transform.position - camStart;
            float d = Flat3(to).magnitude;
            float angle = Vector3.Angle(viewDir, Flat(to));
            float score = d + (angle > 30f ? 1000f : 0f) + (d < zH * 1.3f ? 500f : 0f);
            if (score < bestScore) { bestScore = score; featured = z; }
        }

        Transform ft = featured.enemy.transform;
        float fH = ZombieHeight(featured);
        if (featured.agent != null && featured.agent.isOnNavMesh) { featured.agent.isStopped = true; featured.agent.velocity = Vector3.zero; }
        SetAnim(featured.animator, false, true);

        Vector3 toF = Flat(ft.position - camStart);
        float travel = Mathf.Max(0f, Flat3(ft.position - camStart).magnitude - fH * 1.6f) * 0.6f;

        ShowSub(subZombies2, 2f);
        float[] burst = { 0.55f, 0.68f, 0.82f };
        int fired = 0;
        yield return Shot(3.4f, t =>
        {
            float e = EaseOut(t);
            FaceCamera(ft, 5f);
            foreach (Transform s in shooters) FaceCamera(s, 4f);

            // Rajada de 3 tiros na direção da câmera; o último corta a cena
            if (fired < burst.Length && t > burst[fired])
            {
                fired++;
                bool last = fired == burst.Length;
                ZombieShot(ft, 1f);
                StartCoroutine(GunshotFlash(last ? 0.9f : 0.35f));
            }

            Vector3 chest = HeadPoint(ft, fH) - Vector3.up * fH * 0.05f;
            Vector3 pos = camStart + toF * travel * e + Vector3.up * fH * 0.08f * e;
            Vector3 look = Vector3.Lerp(look0, chest, EaseInOut(Mathf.Clamp01(t * 2f)));
            return (pos, look, Mathf.Lerp(-1f, -5f, e));
        }, 44f, 26f);

        // Corte seco depois do tiro
        SetAlpha(fade, 1f);
        SetAnim(featured.animator, false, false);
        yield return new WaitForSeconds(0.35f);
    }

    private IEnumerator StreetDrive(float dur)
    {
        float total = StreetLength();
        float s0 = Mathf.Min(3f, total * 0.1f);
        float s1 = Mathf.Max(s0 + 1f, Mathf.Min(Mathf.Min(streetDriveLength, total - 10f), driveLimit));
        dur = Mathf.Clamp((s1 - s0) / 5f, 4.5f, dur);

        yield return Shot(dur, t =>
        {
            float s = Mathf.Lerp(s0, s1, EaseInOut(t));
            Vector3 p = StreetPoint(s);
            Vector3 ahead = StreetPoint(s + 10f);

            // Inclina levemente nas curvas
            Vector3 d0 = Flat(StreetPoint(s + 1f) - p);
            Vector3 d1 = Flat(StreetPoint(s + 9f) - StreetPoint(s + 8f));
            float turn = Vector3.SignedAngle(d0, d1, Vector3.up);
            float roll = Mathf.Clamp(-turn * 0.15f, -6f, 6f);

            float bob = Mathf.Sin(s * 0.9f) * 0.08f;
            Vector3 pos = p + Vector3.up * (streetCamHeight + bob);
            Vector3 look = ahead + Vector3.up * (streetCamHeight - 0.7f);
            return (pos, look, roll);
        }, 62f, 54f, safetyFocus: t => StreetPoint(Mathf.Lerp(s0, s1, EaseInOut(t)) + 2f) + Vector3.up * streetCamHeight);
    }

    private IEnumerator ObjectReveal(Transform target, Color accent, float dur)
    {
        Bounds b = GetBounds(target);
        Vector3 c = b.size == Vector3.zero ? target.position : b.center;
        float r = Mathf.Max(b.extents.magnitude, 0.15f);

        // Procura o arco de 60° com mais espaço livre ao redor do objeto (lado da rua, nunca o lado da parede)
        const int samples = 72;            // a cada 5°
        const int arcSamples = 13;         // 60°
        float[] clear = new float[samples];
        Vector3 probe = c + Vector3.up * (r * 0.5f + 0.3f);
        for (int i = 0; i < samples; i++)
        {
            float a = i * 5f * Mathf.Deg2Rad;
            clear[i] = RayDistance(probe, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), 10f);
        }
        int bestStart = 0;
        float bestMin = -1f;
        for (int s = 0; s < samples; s++)
        {
            float m = float.MaxValue;
            for (int k = 0; k < arcSamples; k++) m = Mathf.Min(m, clear[(s + k) % samples]);
            if (m > bestMin) { bestMin = m; bestStart = s; }
        }
        float arcFrom = bestStart * 5f;
        float arcTo = arcFrom + (arcSamples - 1) * 5f;
        float midA = (arcFrom + arcTo) * 0.5f * Mathf.Deg2Rad;
        Vector3 open = new Vector3(Mathf.Cos(midA), 0f, Mathf.Sin(midA));

        float maxRadius = Mathf.Max(0.6f, (bestMin - 0.5f) / 1.35f);
        float radius = Mathf.Clamp(r * 4.5f, 0.6f, maxRadius);

        // Luz que "chama" o olhar para o objeto
        GameObject lightGO = new GameObject("Cutscene Light");
        transientObjects.Add(lightGO);
        lightGO.transform.position = c + Vector3.up * (r + 0.6f) + open * (r + 0.4f);
        Light l = lightGO.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = accent;
        l.range = r * 6f + 3f;
        l.shadows = LightShadows.None;

        dofTarget = c;
        dof.active = true;

        yield return Shot(dur, t =>
        {
            float e = EaseInOut(t);
            float ang = Mathf.Lerp(arcFrom, arcTo, e) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
            float rad = Mathf.Lerp(radius * 1.35f, radius * 0.85f, e);
            float h = Mathf.Lerp(r * 1.6f + 0.6f, r * 0.5f + 0.15f, e);
            l.intensity = 2.5f + Mathf.Sin(Time.time * 4f) * 1.2f;
            return (c + dir * rad + Vector3.up * h, c, Mathf.Lerp(-5f, 2f, e));
        }, 40f, 30f);

        dof.active = false;
        dofTarget = null;
        Destroy(lightGO);
    }

    private void FaceCamera(Transform t, float speed)
    {
        Vector3 face = Flat(cam.transform.position - t.position);
        if (face != Vector3.zero) t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(face), Time.deltaTime * speed);
    }

    // Som do tiro do zumbi (o mesmo do jogo) + clarão laranja na arma
    private void ZombieShot(Transform shooter, float volumeScale)
    {
        Bounds b = GetBounds(shooter);
        float h = b.size.y > 0.5f ? b.min.y + b.size.y * 0.6f : shooter.position.y + 1.3f;
        Vector3 muzzle = new Vector3(shooter.position.x, h, shooter.position.z) + shooter.forward * 0.7f;
        StartCoroutine(MuzzleLight(muzzle));

        if (zombieShotClip == null) return;
        float dist = Vector3.Distance(cam.transform.position, muzzle);
        float vol = zombieShotVolume * volumeScale * Mathf.Lerp(1f, 0.45f, Mathf.InverseLerp(3f, 25f, dist));
        float pitch = UnityEngine.Random.Range(0.9f, 1.08f);

        if (AudioManager.Instance != null) AudioManager.Instance.PlaySFX(zombieShotClip, vol, pitch);
        else { sfx.pitch = pitch; sfx.PlayOneShot(zombieShotClip, vol); }
    }

    private IEnumerator MuzzleLight(Vector3 pos)
    {
        GameObject go = new GameObject("Cutscene Muzzle");
        transientObjects.Add(go);
        go.transform.position = pos;
        Light l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.7f, 0.3f);
        l.range = 6f;
        l.intensity = 8f;
        l.shadows = LightShadows.None;
        yield return new WaitForSeconds(0.06f);
        Destroy(go);
    }

    private IEnumerator GunshotFlash(float strength)
    {
        shake = Mathf.Max(shake, 1.4f * strength);
        SetAlpha(flash, strength);
        chroma.intensity.value = Mathf.Max(0.12f, strength);
        yield return null;
        yield return null;
        StartCoroutine(FadeTo(flash, 0f, 0.25f));
        for (float e = 0f; e < 0.4f; e += Time.deltaTime)
        {
            chroma.intensity.value = Mathf.Lerp(Mathf.Max(0.12f, strength), 0.12f, e / 0.4f);
            yield return null;
        }
        chroma.intensity.value = 0.12f;
    }

    // ---------------------------------------------------------------- motor de câmera

    private IEnumerator Shot(float dur, Func<float, (Vector3 pos, Vector3 look, float roll)> pose, float fovFrom, float fovTo,
                             Func<float, Vector3> safetyFocus = null)
    {
        safeSmooth = -1f;
        for (float e = 0f; e < dur; e += Time.deltaTime)
        {
            ApplyShot(e / dur, pose, fovFrom, fovTo, safetyFocus);
            yield return null;
        }
        ApplyShot(1f, pose, fovFrom, fovTo, safetyFocus);
    }

    private void ApplyShot(float t, Func<float, (Vector3 pos, Vector3 look, float roll)> pose, float fovFrom, float fovTo, Func<float, Vector3> safetyFocus)
    {
        (Vector3 pos, Vector3 look, float roll) = pose(t);

        // Nunca atravessa prédio/parede: recua a câmera até o primeiro obstáculo entre ela e o que está filmando
        pos = SafePosition(safetyFocus != null ? safetyFocus(t) : look, pos);
        pos = KeepAboveGround(pos);

        Vector3 dir = look - pos;
        Quaternion rot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir) : cam.transform.rotation;

        float tt = Time.time * 0.35f;
        float nx = (Mathf.PerlinNoise(tt, 0.1f) - 0.5f) * 2f * handheld;
        float ny = (Mathf.PerlinNoise(0.7f, tt) - 0.5f) * 2f * handheld;
        float nz = (Mathf.PerlinNoise(tt, 3.3f) - 0.5f) * handheld;

        shake = Mathf.MoveTowards(shake, 0f, Time.deltaTime * 3f);
        float st = Time.time * 25f;
        float sx = (Mathf.PerlinNoise(st, 7.1f) - 0.5f) * 2f * shake;
        float sy = (Mathf.PerlinNoise(9.2f, st) - 0.5f) * 2f * shake;

        cam.transform.SetPositionAndRotation(pos, rot * Quaternion.Euler(nx + sx, ny + sy, roll + nz));
        cam.fieldOfView = Mathf.Lerp(fovFrom, fovTo, EaseInOut(t));

        if (dofTarget.HasValue)
            dof.focusDistance.value = Vector3.Distance(pos, dofTarget.Value);
    }

    private Vector3 SafePosition(Vector3 focus, Vector3 desired)
    {
        Vector3 d = desired - focus;
        float dist = d.magnitude;
        if (dist < 0.01f) return desired;
        Vector3 dir = d / dist;

        float allowed = dist;

        // Raio fino: pega paredes mesmo quando o alvo está encostado nelas
        // (o SphereCast ignora tudo que já toca a esfera no início).
        foreach (RaycastHit h in Physics.RaycastAll(focus, dir, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (ignoredColliders.Contains(h.collider)) continue;
            allowed = Mathf.Min(allowed, h.distance - 0.35f);
        }
        // Raio grosso: dá folga para a lente não encostar na parede
        foreach (RaycastHit h in Physics.SphereCastAll(focus, 0.3f, dir, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (h.distance <= 0f || ignoredColliders.Contains(h.collider)) continue;
            allowed = Mathf.Min(allowed, h.distance - 0.15f);
        }
        allowed = Mathf.Max(allowed, 0.3f);

        // Encolhe na hora (para nunca entrar no prédio) e volta suave (para não dar tranco)
        if (safeSmooth < 0f || allowed < safeSmooth) safeSmooth = allowed;
        else safeSmooth = Mathf.MoveTowards(safeSmooth, allowed, Time.deltaTime * 4f);

        return focus + dir * Mathf.Min(dist, safeSmooth);
    }

    private Vector3 KeepAboveGround(Vector3 pos)
    {
        RaycastHit[] hits = Physics.RaycastAll(pos + Vector3.up * 1.5f, Vector3.down, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (RaycastHit h in hits)
        {
            if (ignoredColliders.Contains(h.collider)) continue;
            if (h.point.y > best && h.point.y <= pos.y + 0.3f) best = h.point.y;
        }
        if (best > float.NegativeInfinity && pos.y < best + 0.3f) pos.y = best + 0.3f;
        return pos;
    }

    // Direção horizontal com mais espaço livre (normalmente o eixo da rua)
    private Vector3 OpenDirection(Vector3 origin, float maxDist, out float clearance)
    {
        Vector3 best = Vector3.forward;
        clearance = -1f;
        Vector3 toPlayer = Flat(player.position - origin);
        const int count = 24;
        for (int i = 0; i < count; i++)
        {
            float a = i * Mathf.PI * 2f / count;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float d = RayDistance(origin, dir, maxDist);
            // pequeno desempate a favor do lado do jogador
            float score = d + Vector3.Dot(dir, toPlayer) * 0.5f;
            if (score > clearance + 0.01f || clearance < 0f)
            {
                clearance = score;
                best = dir;
            }
        }
        clearance = RayDistance(origin, best, maxDist);
        return best;
    }

    private float RayDistance(Vector3 origin, Vector3 dir, float maxDist)
    {
        RaycastHit[] hits = Physics.RaycastAll(origin, dir, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = maxDist;
        foreach (RaycastHit h in hits)
        {
            if (ignoredColliders.Contains(h.collider)) continue;
            if (h.distance < best) best = h.distance;
        }
        return best;
    }

    private float SphereDistance(Vector3 origin, float radius, Vector3 dir, float maxDist)
    {
        float best = maxDist;
        foreach (RaycastHit h in Physics.SphereCastAll(origin, radius, dir, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (h.distance <= 0f || ignoredColliders.Contains(h.collider)) continue;
            if (h.distance < best) best = h.distance;
        }
        return best;
    }

    // ---------------------------------------------------------------- caminho pela rua

    // Caminho = a rua para onde o jogador está olhando (reta, longa, sem virar em prédio).
    // Se não houver rua livre à frente, usa a NavMesh até a seringa.
    // Depois empurra cada ponto para o meio da rua, medindo a distância até as paredes dos dois lados.
    private List<Vector3> BuildStreetPath()
    {
        Vector3 start = player.position;
        if (NavMesh.SamplePosition(start, out NavMeshHit ground, 6f, NavMesh.AllAreas)) start = ground.position;

        Vector3 fwd = Flat(mainCam.transform.forward);
        if (fwd == Vector3.zero) fwd = Flat(player.forward);
        float freeAhead = RayDistance(start + Vector3.up * streetCamHeight, fwd, 160f) - 10f;

        // O passeio no chão para antes de barricadas/contêineres (medido em várias alturas)
        driveLimit = Mathf.Min(
            SphereDistance(start + Vector3.up * 1f, 0.8f, fwd, 160f),
            SphereDistance(start + Vector3.up * (streetCamHeight + 0.5f), 0.8f, fwd, 160f)) - 22f;

        List<Vector3> corners = new List<Vector3>();
        if (freeAhead >= 30f)
        {
            corners.Add(start);
            corners.Add(start + fwd * freeAhead);
        }

        Transform goalT = FindSyringe();
        if (goalT == null) { Totem t = FindObjectOfType<Totem>(); if (t != null) goalT = t.transform; }

        if (corners.Count < 2 && goalT != null
            && NavMesh.SamplePosition(start, out NavMeshHit a, 6f, NavMesh.AllAreas)
            && NavMesh.SamplePosition(goalT.position, out NavMeshHit b, 15f, NavMesh.AllAreas))
        {
            NavMeshPath path = new NavMeshPath();
            if (NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path)
                && path.status != NavMeshPathStatus.PathInvalid && path.corners.Length >= 2)
            {
                corners.AddRange(path.corners);
            }
        }

        if (corners.Count < 2)
        {
            Vector3 f = Flat(player.forward);
            corners.Add(start);
            corners.Add(start + f * (streetDriveLength + 20f));
        }

        List<Vector3> pts = Resample(corners, StreetStep, streetDriveLength + 30f);
        if (pts.Count < 2) pts.Add(pts[0] + Flat(player.forward) * StreetStep);

        // Centraliza
        const float maxSide = 25f;
        float[] offsets = new float[pts.Count];
        Vector3[] rights = new Vector3[pts.Count];
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 tangent = Flat(pts[Mathf.Min(i + 1, pts.Count - 1)] - pts[Mathf.Max(i - 1, 0)]);
            if (tangent == Vector3.zero) tangent = Flat(player.forward);
            Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
            rights[i] = right;

            Vector3 o = pts[i] + Vector3.up * streetCamHeight;
            float l = RayDistance(o, -right, maxSide);
            float r = RayDistance(o, right, maxSide);

            float off = 0f;
            if (l < maxSide && r < maxSide) off = (r - l) * 0.5f;
            else if (l < 6f) off = 6f - l;
            else if (r < 6f) off = -(6f - r);
            offsets[i] = Mathf.Clamp(off, -12f, 12f);
        }

        // Suaviza os deslocamentos para a câmera não "serpentear"
        for (int pass = 0; pass < 5; pass++)
        {
            float[] tmp = (float[])offsets.Clone();
            for (int i = 1; i < pts.Count - 1; i++)
                tmp[i] = offsets[i - 1] * 0.25f + offsets[i] * 0.5f + offsets[i + 1] * 0.25f;
            offsets = tmp;
        }

        for (int i = 0; i < pts.Count; i++)
            pts[i] += rights[i] * offsets[i];

        return pts;
    }

    private static List<Vector3> Resample(List<Vector3> poly, float step, float maxLen)
    {
        List<Vector3> result = new List<Vector3> { poly[0] };
        float carried = 0f;
        float total = 0f;
        for (int i = 0; i < poly.Count - 1 && total < maxLen; i++)
        {
            Vector3 a = poly[i], b = poly[i + 1];
            float segLen = Vector3.Distance(a, b);
            float pos = step - carried;
            while (pos <= segLen && total < maxLen)
            {
                result.Add(Vector3.Lerp(a, b, pos / segLen));
                total += step;
                pos += step;
            }
            carried = segLen - (pos - step);
        }
        return result;
    }

    private float StreetLength() => (street.Count - 1) * StreetStep;

    // Ponto suave (Catmull-Rom) a 's' metros do início do caminho
    private Vector3 StreetPoint(float s)
    {
        int n = street.Count;
        if (n == 1) return street[0];
        float f = Mathf.Clamp(s / StreetStep, 0f, n - 1.001f);
        int i = Mathf.FloorToInt(f);
        float u = f - i;
        Vector3 p0 = street[Mathf.Max(i - 1, 0)];
        Vector3 p1 = street[i];
        Vector3 p2 = street[Mathf.Min(i + 1, n - 1)];
        Vector3 p3 = street[Mathf.Min(i + 2, n - 1)];
        return 0.5f * ((2f * p1) + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u + (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u);
    }

    // ---------------------------------------------------------------- cena

    private void Freeze()
    {
        DisableAll<PlayerMovement>();
        DisableAll<CameraControl>();
        DisableAll<GunClass>();
        DisableAll<PlayerInteractor>();
        // Barras de vida dos zumbis guardam Camera.main; ficam pausadas até a câmera do jogo voltar
        DisableAll<LookAtCamera>();

        foreach (Collider c in player.GetComponentsInChildren<Collider>()) ignoredColliders.Add(c);

        // A câmera nunca deve filmar a cápsula do jogador
        foreach (Renderer r in player.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled) continue;
            r.enabled = false;
            hiddenRenderers.Add(r);
        }

        foreach (Enemy e in FindObjectsOfType<Enemy>())
        {
            EnemySnapshot snap = new EnemySnapshot
            {
                enemy = e,
                agent = e.GetComponent<NavMeshAgent>(),
                animator = e.GetComponentInChildren<Animator>(),
                position = e.transform.position,
                rotation = e.transform.rotation,
            };
            if (snap.agent != null)
            {
                snap.speed = snap.agent.speed;
                if (snap.agent.isOnNavMesh) { snap.agent.isStopped = true; snap.agent.velocity = Vector3.zero; }
            }
            SetAnim(snap.animator, false, false);
            enemies.Add(snap);

            if (e.enabled) { e.enabled = false; disabledBehaviours.Add(e); }
            foreach (Collider c in e.GetComponentsInChildren<Collider>()) ignoredColliders.Add(c);

            // Esconde a barra de vida para os planos ficarem limpos
            foreach (Canvas c in e.GetComponentsInChildren<Canvas>())
            {
                if (!c.enabled) continue;
                c.enabled = false;
                hiddenCanvases.Add(c);
            }
        }

        brain = mainCam.GetComponent("CinemachineBrain") as Behaviour;
        if (brain != null && brain.enabled) { brain.enabled = false; disabledBehaviours.Add(brain); }

        foreach (Canvas c in FindObjectsOfType<Canvas>())
        {
            if (!c.isRootCanvas || c.renderMode == RenderMode.WorldSpace || !c.enabled) continue;
            c.enabled = false;
            hiddenCanvases.Add(c);
        }
    }

    private void DisableAll<T>() where T : Behaviour
    {
        foreach (T b in FindObjectsOfType<T>())
        {
            if (!b.enabled) continue;
            b.enabled = false;
            disabledBehaviours.Add(b);
        }
    }

    private IEnumerator EndToGameplay()
    {
        finishing = true;
        restored = true;
        SetAlpha(fade, 1f);

        // Limpa tudo o que a cutscene mexeu
        foreach (GameObject go in transientObjects) if (go != null) Destroy(go);
        transientObjects.Clear();

        foreach (EnemySnapshot z in enemies)
        {
            if (z.enemy == null) continue;
            if (z.agent != null && z.agent.isOnNavMesh)
            {
                z.agent.Warp(z.position);
                z.agent.speed = z.speed;
                z.agent.ResetPath();
                z.agent.isStopped = false;
            }
            else
            {
                z.enemy.transform.position = z.position;
            }
            z.enemy.transform.rotation = z.rotation;
            SetAnim(z.animator, false, false);
        }

        foreach (Behaviour b in disabledBehaviours) if (b != null) b.enabled = true;
        foreach (Canvas c in hiddenCanvases) if (c != null) c.enabled = true;
        foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = true;

        mainCam.enabled = true;
        if (cam != null) Destroy(cam.gameObject);
        if (volumeGO != null) Destroy(volumeGO);

        if (titleCo != null) StopCoroutine(titleCo);
        if (subCo != null) StopCoroutine(subCo);
        titleText.alpha = 0f; kickerText.alpha = 0f; SetAlpha(titleLine, 0f);
        subText.alpha = 0f; skipText.alpha = 0f; SetAlpha(skipFill, 0f);
        SetAlpha(flash, 0f);

        // Já estamos no jogo por baixo do preto: só clareia
        StartCoroutine(Bars(0f, 1f));
        yield return FadeTo(fade, 0f, 1.3f);

        Destroy(uiRoot);
        if (profile != null) Destroy(profile);
        if (sfx != null) Destroy(sfx);
        Destroy(this);
    }

    private bool PickHorde(out List<EnemySnapshot> horde, out Vector3 center)
    {
        horde = new List<EnemySnapshot>();
        center = Vector3.zero;
        if (enemies.Count == 0) return false;

        // Zumbi com mais vizinhos num raio de 20m (desempate: mais perto do jogador)
        int bestCount = -1;
        float bestDist = float.MaxValue;
        EnemySnapshot pivot = enemies[0];
        foreach (EnemySnapshot a in enemies)
        {
            int count = 0;
            foreach (EnemySnapshot b in enemies)
                if (Vector3.Distance(a.position, b.position) < 20f) count++;
            float dist = Vector3.Distance(a.position, player.position);
            if (count > bestCount || (count == bestCount && dist < bestDist))
            {
                bestCount = count;
                bestDist = dist;
                pivot = a;
            }
        }

        foreach (EnemySnapshot b in enemies)
        {
            if (Vector3.Distance(pivot.position, b.position) < 20f)
            {
                horde.Add(b);
                center += b.position;
            }
        }
        center /= horde.Count;
        return true;
    }

    private static Transform FindSyringe()
    {
        GameObject[] items;
        try { items = GameObject.FindGameObjectsWithTag("Item"); }
        catch (UnityException) { items = new GameObject[0]; }
        foreach (GameObject go in items)
            if (go.activeInHierarchy) return go.transform;
        return null;
    }

    private static void SetAnim(Animator a, bool chasing, bool shooting)
    {
        if (a == null || a.runtimeAnimatorController == null) return;
        foreach (AnimatorControllerParameter p in a.parameters)
        {
            if (p.type != AnimatorControllerParameterType.Bool) continue;
            if (p.name == "isChasing") a.SetBool(p.nameHash, chasing);
            else if (p.name == "isShooting") a.SetBool(p.nameHash, shooting);
        }
    }

    private static Bounds GetBounds(Transform t)
    {
        Bounds b = new Bounds(t.position, Vector3.zero);
        bool has = false;
        foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (!has) { b = r.bounds; has = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    // ---------------------------------------------------------------- construção

    private void BuildCamera()
    {
        GameObject go = new GameObject("Cutscene Camera");
        cam = go.AddComponent<Camera>();
        cam.CopyFrom(mainCam);
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = Mathf.Max(mainCam.farClipPlane, 600f);
        cam.depth = mainCam.depth + 10;

        UniversalAdditionalCameraData src = mainCam.GetUniversalAdditionalCameraData();
        UniversalAdditionalCameraData dst = cam.GetUniversalAdditionalCameraData();
        dst.renderPostProcessing = true;
        dst.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        dst.antialiasingQuality = AntialiasingQuality.High;
        dst.volumeLayerMask = src.volumeLayerMask;
        dst.renderShadows = src.renderShadows;

        go.transform.SetPositionAndRotation(mainCam.transform.position, mainCam.transform.rotation);
        mainCam.enabled = false;
    }

    private void BuildVolume()
    {
        volumeGO = new GameObject("Cutscene Volume");
        int mask = cam.GetUniversalAdditionalCameraData().volumeLayerMask.value;
        for (int i = 0; i < 32; i++)
        {
            if ((mask & (1 << i)) != 0) { volumeGO.layer = i; break; }
        }

        volume = volumeGO.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100f;
        volume.weight = 1f;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        volume.sharedProfile = profile;

        dof = profile.Add<DepthOfField>();
        dof.mode.Override(DepthOfFieldMode.Bokeh);
        dof.focusDistance.Override(5f);
        dof.focalLength.Override(85f);
        dof.aperture.Override(2.2f);
        dof.active = false;

        Vignette v = profile.Add<Vignette>();
        v.intensity.Override(0.38f);
        v.smoothness.Override(0.5f);

        FilmGrain g = profile.Add<FilmGrain>();
        g.type.Override(FilmGrainLookup.Medium1);
        g.intensity.Override(0.35f);

        chroma = profile.Add<ChromaticAberration>();
        chroma.intensity.Override(0.12f);

        ColorAdjustments ca = profile.Add<ColorAdjustments>();
        ca.contrast.Override(12f);
        ca.saturation.Override(-12f);
    }

    private void BuildAudio()
    {
        sfx = gameObject.AddComponent<AudioSource>();
        sfx.playOnAwake = false;
        sfx.spatialBlend = 0f;

        // Sem clip definido: pega o mesmo som de tiro que o Enemy usa no jogo
        if (zombieShotClip == null)
        {
            Enemy e = FindObjectOfType<Enemy>();
            FieldInfo f = typeof(Enemy).GetField("bulletSound", BindingFlags.Instance | BindingFlags.NonPublic);
            if (e != null && f != null) zombieShotClip = f.GetValue(e) as AudioClip;
        }
    }

    private void BuildUI()
    {
        uiRoot = new GameObject("Cutscene UI");
        Canvas canvas = uiRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        CanvasScaler scaler = uiRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        Transform root = uiRoot.transform;

        // Barras de cinema
        barTop = MakeImage("Bar Top", root, Color.black);
        Anchor(barTop.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 0f));
        barBottom = MakeImage("Bar Bottom", root, Color.black);
        Anchor(barBottom.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 0f));

        // Título
        titleRoot = new GameObject("Title", typeof(RectTransform)).GetComponent<RectTransform>();
        titleRoot.SetParent(root, false);
        Anchor(titleRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1600f, 400f));

        kickerText = MakeText("Kicker", titleRoot, 30f, FontStyles.Bold);
        kickerText.characterSpacing = 25f;
        Anchor(kickerText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 100f), new Vector2(1600f, 50f));

        titleText = MakeText("Title Text", titleRoot, 120f, FontStyles.Bold);
        Anchor(titleText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1600f, 160f));

        titleLine = MakeImage("Title Line", titleRoot, Red);
        Anchor(titleLine.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -78f), new Vector2(0f, 4f));

        // Legenda
        subText = MakeText("Subtitle", root, 40f, FontStyles.Normal);
        Anchor(subText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 165f), new Vector2(1600f, 70f));

        // Dica de pular
        skipText = MakeText("Skip", root, 20f, FontStyles.Bold);
        skipText.text = "SEGURE [ESPAÇO] PARA PULAR";
        skipText.alignment = TextAlignmentOptions.Right;
        skipText.characterSpacing = 8f;
        skipText.alpha = 0.55f;
        Anchor(skipText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-60f, 52f), new Vector2(600f, 30f));

        skipFill = MakeImage("Skip Fill", root, new Color(1f, 1f, 1f, 0.8f));
        Anchor(skipFill.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(-360f, 44f), new Vector2(300f, 3f));
        skipFill.rectTransform.localScale = new Vector3(0f, 1f, 1f);

        // Flash e fade por cima de tudo
        flash = MakeImage("Flash", root, new Color(1f, 1f, 1f, 0f));
        Stretch(flash.rectTransform);
        fade = MakeImage("Fade", root, Color.black);
        Stretch(fade.rectTransform);

        titleText.alpha = 0f;
        kickerText.alpha = 0f;
        subText.alpha = 0f;
        SetAlpha(titleLine, 0f);
    }

    private static Image MakeImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static TextMeshProUGUI MakeText(string name, Transform parent, float size, FontStyles style)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = size;
        t.fontStyle = style;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.raycastTarget = false;
        t.enableWordWrapping = false;

        // Sombra suave para ler bem em qualquer fundo
        Material m = t.fontMaterial;
        if (m != null && m.HasProperty("_UnderlayColor"))
        {
            m.EnableKeyword("UNDERLAY_ON");
            m.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.75f));
            m.SetFloat("_UnderlayOffsetX", 0.4f);
            m.SetFloat("_UnderlayOffsetY", -0.4f);
            m.SetFloat("_UnderlaySoftness", 0.6f);
        }
        return t;
    }

    private static void Anchor(RectTransform rt, Vector2 min, Vector2 max, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ---------------------------------------------------------------- UI animada

    private void ShowTitle(string kicker, string text, Color accent, float hold)
    {
        if (titleCo != null) StopCoroutine(titleCo);
        titleCo = StartCoroutine(TitleRoutine(kicker, text, accent, hold));
    }

    private IEnumerator TitleRoutine(string kicker, string text, Color accent, float hold)
    {
        titleText.text = text;
        kickerText.text = kicker ?? "";
        kickerText.color = accent;
        titleLine.color = accent;

        const float inT = 0.6f, outT = 0.7f;
        float total = inT + hold + outT;
        for (float e = 0f; e < total; e += Time.deltaTime)
        {
            float a = Mathf.Clamp01(e / inT) * Mathf.Clamp01((total - e) / outT);
            titleText.alpha = a;
            kickerText.alpha = a;
            SetAlpha(titleLine, a);

            // Espaçamento abrindo devagar: clássico de trailer
            titleText.characterSpacing = Mathf.Lerp(4f, 28f, e / total);
            titleRoot.localScale = Vector3.one * Mathf.Lerp(1.08f, 1f, EaseOut(Mathf.Clamp01(e / 1.4f)));
            titleLine.rectTransform.sizeDelta = new Vector2(Mathf.Lerp(0f, 560f, EaseOut(Mathf.Clamp01((e - 0.2f) / 1f))), 4f);
            yield return null;
        }
        titleText.alpha = 0f;
        kickerText.alpha = 0f;
        SetAlpha(titleLine, 0f);
    }

    private void ShowSub(string text, float hold)
    {
        if (subCo != null) StopCoroutine(subCo);
        subCo = StartCoroutine(SubRoutine(text, hold));
    }

    private IEnumerator SubRoutine(string text, float hold)
    {
        subText.text = text;
        subText.alpha = 1f;
        subText.maxVisibleCharacters = 0;
        subText.ForceMeshUpdate();
        int n = subText.textInfo.characterCount;

        for (float c = 0f; c < n; c += Time.deltaTime * 45f)
        {
            subText.maxVisibleCharacters = (int)c;
            yield return null;
        }
        subText.maxVisibleCharacters = n;

        yield return new WaitForSeconds(hold);
        for (float e = 0f; e < 0.4f; e += Time.deltaTime)
        {
            subText.alpha = 1f - e / 0.4f;
            yield return null;
        }
        subText.alpha = 0f;
    }

    private IEnumerator Bars(float height, float dur)
    {
        float from = barTop.rectTransform.sizeDelta.y;
        for (float e = 0f; e < dur; e += Time.deltaTime)
        {
            float h = Mathf.Lerp(from, height, EaseInOut(e / dur));
            barTop.rectTransform.sizeDelta = new Vector2(0f, h);
            barBottom.rectTransform.sizeDelta = new Vector2(0f, h);
            yield return null;
        }
        barTop.rectTransform.sizeDelta = new Vector2(0f, height);
        barBottom.rectTransform.sizeDelta = new Vector2(0f, height);
    }

    private IEnumerator DipToBlack()
    {
        yield return FadeTo(fade, 1f, 0.22f);
        StartCoroutine(FadeTo(fade, 0f, 0.45f));
    }

    private IEnumerator FadeText(TextMeshProUGUI t, float target, float dur)
    {
        float from = t.alpha;
        for (float e = 0f; e < dur; e += Time.deltaTime)
        {
            t.alpha = Mathf.Lerp(from, target, e / dur);
            yield return null;
        }
        t.alpha = target;
    }

    private IEnumerator FadeTo(Image img, float target, float dur)
    {
        float from = img.color.a;
        for (float e = 0f; e < dur; e += Time.deltaTime)
        {
            SetAlpha(img, Mathf.Lerp(from, target, e / dur));
            yield return null;
        }
        SetAlpha(img, target);
    }

    private static void SetAlpha(Graphic g, float a)
    {
        Color c = g.color;
        c.a = a;
        g.color = c;
    }

    private void Later(float delay, Action action) => StartCoroutine(LaterRoutine(delay, action));

    private static IEnumerator LaterRoutine(float delay, Action action)
    {
        yield return new WaitForSeconds(delay);
        action();
    }

    // ---------------------------------------------------------------- utilidades

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.zero;
    }

    private static Vector3 Flat3(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    private static float EaseInOut(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * t * (t * (6f * t - 15f) + 10f);
    }

    private static float EaseOut(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - (1f - t) * (1f - t) * (1f - t);
    }

    private void OnDestroy()
    {
        // Garante que o jogo nunca fique travado se o objeto for destruído no meio
        if (!restored && mainCam != null && !mainCam.enabled)
        {
            foreach (Behaviour b in disabledBehaviours) if (b != null) b.enabled = true;
            foreach (Canvas c in hiddenCanvases) if (c != null) c.enabled = true;
            foreach (Renderer r in hiddenRenderers) if (r != null) r.enabled = true;
            foreach (EnemySnapshot z in enemies)
                if (z.agent != null && z.agent.isOnNavMesh) { z.agent.speed = z.speed; z.agent.isStopped = false; }
            mainCam.enabled = true;
            if (cam != null) Destroy(cam.gameObject);
            if (volumeGO != null) Destroy(volumeGO);
            if (uiRoot != null) Destroy(uiRoot);
        }
    }
}
