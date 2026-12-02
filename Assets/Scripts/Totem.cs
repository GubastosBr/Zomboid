using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Totem : MonoBehaviour
{
    [SerializeField] private string itemTag = "Item";
    [SerializeField] private GameObject itemPrefab;
    [SerializeField] private Transform itemSpawnPoint;

    public void Deposit(PlayerInteractor player)
    {
        if (itemTag == "Item" && player.hasItem)
        {
            player.hasItem = false;
            player.itemIcon.SetActive(false);

            GameObject item = Instantiate(itemPrefab, itemSpawnPoint.position, itemSpawnPoint.rotation);
            item.tag = "Item";
            Invoke(nameof(CarregarCena), 2);


        }

    }

    private void CarregarCena()
    {
        SceneManager.LoadScene("Win");
    }

}