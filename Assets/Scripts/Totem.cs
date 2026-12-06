using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Totem : MonoBehaviour
{
    [SerializeField] private string itemTag = "Item";
    [SerializeField] private GameObject itemPrefab;
    [SerializeField] private Transform itemSpawnPoint;
    [Tooltip("Escala final (no mundo) do item que nasce no totem.")]
    [SerializeField] private float itemScale = 11f;

    private Transform itemSocket;

    private void Awake()
    {
        itemSocket = CreateItemSocket();
    }

    // Socket filho do itemSpawnPoint que cancela a escala herdada do totem
    // e aplica itemScale, para o item ficar com escala de mundo exatamente itemScale.
    private Transform CreateItemSocket()
    {
        Transform socket = new GameObject("ItemSocket").transform;
        socket.SetParent(itemSpawnPoint, false);

        Vector3 parentScale = itemSpawnPoint.lossyScale;
        socket.localScale = new Vector3(itemScale / parentScale.x, itemScale / parentScale.y, itemScale / parentScale.z);
        return socket;
    }

    public void Deposit(PlayerInteractor player)
    {
        if (itemTag == "Item" && player.hasItem)
        {
            player.hasItem = false;
            player.itemIcon.SetActive(false);

            // Item nasce filho do socket: posição/rotação do spawn point e escala de mundo = itemScale.
            GameObject item = Instantiate(itemPrefab, itemSocket);
            item.transform.localPosition = Vector3.zero;
            item.transform.localRotation = Quaternion.identity;
            item.transform.localScale = Vector3.one;
            item.tag = "Item";
            Invoke(nameof(CarregarCena), 2);


        }

    }

    private void CarregarCena()
    {
        SceneManager.LoadScene("Win");
    }

}