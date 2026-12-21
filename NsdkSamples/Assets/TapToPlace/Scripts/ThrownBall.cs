using System;
using UnityEngine;

/// <summary>A ball thrown by the player. It can score once, then cleans itself up.</summary>
[RequireComponent(typeof(Rigidbody))]
public class ThrownBall : MonoBehaviour
{
    [SerializeField] private float _lifetime = 3f;

    private Action<TapTarget> _onHit;

    public void Throw(Vector3 velocity, Action<TapTarget> onHit)
    {
        _onHit = onHit;
        GetComponent<Rigidbody>().linearVelocity = velocity;
        Destroy(gameObject, _lifetime);
    }

    private void OnCollisionEnter(Collision collision)
    {
        var target = collision.collider.GetComponentInParent<TapTarget>();
        if (_onHit == null || target == null || !target.Hit())
        {
            return;
        }

        _onHit(target);
        _onHit = null;
    }
}
