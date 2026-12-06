using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class GunClass : MonoBehaviour
{
    [SerializeField] private GameObject bulletPrefab;
    [SerializeField] private Transform bulletPoint;
    [SerializeField] private float timeBetweenShots = 0.10f;

    private float nextShootTime;

    [SerializeField] private TextMeshProUGUI ammoText;
    [SerializeField] private float bulletsInMagazine;

    private float bulletsLeft;

    [SerializeField] private float reloadTime;

    private bool isRealoding;


    [SerializeField] private float aimDistance = 100f;
    [SerializeField] private float minAimDistance = 2f;
    [SerializeField] private LayerMask aimMask;

    [SerializeField] private Camera fpsCam;
    [SerializeField] private GameObject muzzlePrefab;
    [Tooltip("Socket onde o muzzle nasce. Se vazio, é criado automaticamente no bulletPoint com escala de mundo 1,1,1.")]
    [SerializeField] private Transform muzzleSocket;

    [SerializeField] private AudioClip bulletSound;
    [SerializeField] private float bulletSoundVolume;
    [SerializeField] private Vector2 shootPitch;






    private void Awake()
    {
        bulletsLeft = bulletsInMagazine;
        UpdateText();

        if (muzzleSocket == null)
        {
            muzzleSocket = CreateMuzzleSocket();
        }
    }

    // Cria um filho do bulletPoint que cancela a escala herdada da arma,
    // para que o muzzle fique com escala de mundo 1,1,1.
    private Transform CreateMuzzleSocket()
    {
        Transform socket = new GameObject("MuzzleSocket").transform;
        socket.SetParent(bulletPoint, false);

        Vector3 parentScale = bulletPoint.lossyScale;
        socket.localScale = new Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
        return socket;
    }


    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.R))
        {
            TryReload();
        }

        if (Input.GetKey(KeyCode.Mouse0) && CanShoot())
        {
            Shoot();
        }
    }

    private void TryReload()
    {
        if (isRealoding || bulletsLeft >= bulletsInMagazine) return;
        {
            StartCoroutine(Reload());
        }
    }

    private IEnumerator Reload()
    {
        isRealoding = true;
        ammoText.SetText("Reloading...");
        yield return new WaitForSeconds(reloadTime);

        bulletsLeft = bulletsInMagazine;
        isRealoding = false;
        UpdateText();
    }


    private bool CanShoot()
    {
        return bulletsLeft > 0 && Time.time >= nextShootTime && !isRealoding;
    }

    private void Shoot()
    {
        // Muzzle nasce como filho do socket: acompanha a arma e fica com escala 1,1,1.
        GameObject muzzle = Instantiate(muzzlePrefab, muzzleSocket);
        muzzle.transform.localPosition = Vector3.zero;
        muzzle.transform.localRotation = Quaternion.identity;
        muzzle.transform.localScale = Vector3.one;
        Instantiate(bulletPrefab, bulletPoint.position, GetAimRotation());

        float pitch = Random.Range(shootPitch.x, shootPitch.y);
        AudioManager.Instance.PlaySFX(bulletSound, bulletSoundVolume, pitch);

        bulletsLeft--;
        nextShootTime = Time.time + timeBetweenShots;
        UpdateText();
    }

    private void UpdateText()
    {
        ammoText.SetText(bulletsLeft + " / " + bulletsInMagazine);
    }

    private Quaternion GetAimRotation()
    {
        Ray aimRay = fpsCam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        float distance = aimDistance;

        if (Physics.Raycast(aimRay, out RaycastHit hit, aimDistance, aimMask))
        {
            distance = Mathf.Max(hit.distance, minAimDistance);
        }

        Vector3 aimPoint = aimRay.GetPoint(distance);
        return Quaternion.LookRotation(aimPoint - bulletPoint.position);


    }


}
