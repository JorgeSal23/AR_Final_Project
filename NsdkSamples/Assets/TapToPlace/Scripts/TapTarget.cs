using System.Collections;
using UnityEngine;

/// <summary>A target that disappears when hit and pops back up shortly after.</summary>
public class TapTarget : MonoBehaviour
{
    [Tooltip("The visible part of the target, including its collider.")]
    [SerializeField] private GameObject _model;
    [SerializeField] private float _respawnDelay = 1.5f;

    /// <summary>Knocks the target down. Returns false if it was already down.</summary>
    public bool Hit()
    {
        if (!_model.activeSelf)
        {
            return false;
        }

        _model.SetActive(false);
        StartCoroutine(PopBackUp());
        return true;
    }

    public void ResetTarget()
    {
        StopAllCoroutines();
        _model.SetActive(true);
    }

    private IEnumerator PopBackUp()
    {
        yield return new WaitForSeconds(_respawnDelay);
        _model.SetActive(true);
    }
}
