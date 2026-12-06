using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class Health : MonoBehaviour
{
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private Image healthBarFill;

    [Header("Derrota (só para o player)")]
    [SerializeField] private string defeatSceneName = "Lose";

    private float currentHealth;
    private bool isDead;

    // O player é quem tem PlayerMovement; inimigos não têm.
    private bool IsPlayer => GetComponent<PlayerMovement>() != null;


    void Start()
    {
        currentHealth = maxHealth;
        UpdateBar();
    }

    public void TakeDamage(float damage)
    {
        if (isDead) return;

        currentHealth -= damage;
        UpdateBar();

        if (currentHealth <= 0)
        {
            Die();
        }
    }

    private void Die()
    {
        isDead = true;

        if (IsPlayer)
        {
            // Destrava o mouse para poder clicar nos botões da cena de derrota.
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(defeatSceneName);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void UpdateBar()
    {
        if (healthBarFill != null)
        {
            healthBarFill.fillAmount = Mathf.Clamp01(currentHealth / maxHealth);
        }
    }
}
