using System.Collections.Generic;
using NianticSpatial.NSDK.AR.Occlusion;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// An AR target game. First the player taps real surfaces to place targets (found with NSDK depth),
/// then taps to throw balls at them before time runs out. Farther hits score more.
/// </summary>
public class TapToPlaceGame : MonoBehaviour
{
    private enum State
    {
        Placing,
        Playing,
        Finished
    }

    private const string BestScoreKey = "TapToPlace.BestScore";

    [Header("Scene references")]
    [SerializeField] private Camera _camera;
    [SerializeField] private NsdkOcclusionExtension _occlusion;
    [SerializeField] private Text _statusText;
    [SerializeField] private Button _startButton;
    [SerializeField] private Button _undoButton;
    [SerializeField] private Button _clearButton;

    [Header("Placing targets")]
    [SerializeField] private TapTarget _targetPrefab;
    [SerializeField] private int _maxTargets = 8;
    [SerializeField] private float _minDistance = 0.3f;
    [SerializeField] private float _maxDistance = 6f;

    [Header("Playing")]
    [SerializeField] private ThrownBall _ballPrefab;
    [SerializeField] private float _roundSeconds = 30f;
    [SerializeField] private float _throwSpeed = 7f;
    [Tooltip("Extra upward speed, so nearby targets don't need to be aimed above.")]
    [SerializeField] private float _throwLift = 1f;
    [SerializeField] private int _pointsPerMeter = 10;

    private readonly List<TapTarget> _targets = new List<TapTarget>();
    private readonly List<RaycastResult> _uiHits = new List<RaycastResult>();
    private State _state = State.Placing;
    private float _timeLeft;
    private int _score;
    private bool _newBest;
    private string _message;
    private float _messageUntil;

    private void Start()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        // Several targets can be on screen, so let NSDK focus on the closest real occluder.
        _occlusion.OcclusionDistanceMode = NsdkOcclusionExtension.OptimalOcclusionDistanceMode.ClosestOccluder;
    }

    private void Update()
    {
        if (_state == State.Playing)
        {
            _timeLeft -= Time.deltaTime;
            if (_timeLeft <= 0f)
            {
                FinishRound();
            }
        }

        if (TryGetTap(out var screenPosition) && !IsOverUI(screenPosition))
        {
            if (_state == State.Placing)
            {
                PlaceOrRemoveTarget(screenPosition);
            }
            else if (_state == State.Playing)
            {
                ThrowBall(screenPosition);
            }
        }

        UpdateUI();
    }

    // ---- Placing targets ----

    private void PlaceOrRemoveTarget(Vector2 screenPosition)
    {
        // Tapping a target that was already placed removes it.
        if (Physics.Raycast(_camera.ScreenPointToRay(screenPosition), out var hit, _maxDistance))
        {
            var existing = hit.collider.GetComponentInParent<TapTarget>();
            if (existing != null)
            {
                _targets.Remove(existing);
                Destroy(existing.gameObject);
                return;
            }
        }

        if (_targets.Count >= _maxTargets)
        {
            ShowMessage("That's the most you can place. Press Start!");
            return;
        }

        if (!TryGetWorldPoint(screenPosition, out var point))
        {
            ShowMessage("Couldn't find a surface there. Try again.");
            return;
        }

        // Stand the target upright, facing the player.
        var awayFromPlayer = Vector3.ProjectOnPlane(point - _camera.transform.position, Vector3.up);
        if (awayFromPlayer.sqrMagnitude < 0.001f)
        {
            awayFromPlayer = Vector3.ProjectOnPlane(_camera.transform.up, Vector3.up);
        }

        // Depth is an estimate, so move the target slightly forward to keep walls from hiding it.
        var direction = awayFromPlayer.normalized;
        _targets.Add(Instantiate(_targetPrefab, point - direction * 0.04f, Quaternion.LookRotation(direction)));
    }

    /// <summary>Finds the real-world position at a point on the screen.</summary>
    private bool TryGetWorldPoint(Vector2 screenPosition, out Vector3 point)
    {
        point = default;
        var x = Mathf.Clamp(Mathf.RoundToInt(screenPosition.x), 0, Screen.width - 1);
        var y = Mathf.Clamp(Mathf.RoundToInt(screenPosition.y), 0, Screen.height - 1);

        // The comparison is false for NaN, so bad depth values are rejected too.
        if (!_occlusion.TryGetDepth(x, y, out var depth) || !(depth >= _minDistance && depth <= _maxDistance))
        {
            return false;
        }

        point = _camera.ScreenToWorldPoint(new Vector3(x, y, depth));
        return true;
    }

    // ---- Playing ----

    private void ThrowBall(Vector2 screenPosition)
    {
        var direction = _camera.ScreenPointToRay(screenPosition).direction;
        var throwPosition = _camera.transform.position + direction * 0.15f;
        var ball = Instantiate(_ballPrefab, throwPosition, Quaternion.identity);

        ball.Throw(direction * _throwSpeed + Vector3.up * _throwLift, target =>
        {
            // Ignore balls that land after the round has ended.
            if (_state != State.Playing)
            {
                return;
            }

            var distance = Vector3.Distance(throwPosition, target.transform.position);
            var points = Mathf.Max(1, Mathf.RoundToInt(distance)) * _pointsPerMeter;
            _score += points;
            ShowMessage($"+{points}!");
        });
    }

    private void FinishRound()
    {
        _state = State.Finished;
        _timeLeft = 0f;
        _newBest = _score > PlayerPrefs.GetInt(BestScoreKey, 0);
        if (_newBest)
        {
            PlayerPrefs.SetInt(BestScoreKey, _score);
            PlayerPrefs.Save();
        }
    }

    // ---- Called by the on-screen buttons ----

    public void StartRound()
    {
        if (_targets.Count == 0)
        {
            return;
        }

        _targets.ForEach(t => t.ResetTarget());
        _score = 0;
        _timeLeft = _roundSeconds;
        _messageUntil = 0f;
        _state = State.Playing;
    }

    public void Undo()
    {
        if (_targets.Count == 0)
        {
            return;
        }

        var last = _targets[_targets.Count - 1];
        _targets.RemoveAt(_targets.Count - 1);
        Destroy(last.gameObject);
    }

    /// <summary>Removes every target and goes back to placing.</summary>
    public void ClearAll()
    {
        _targets.ForEach(t => Destroy(t.gameObject));
        _targets.Clear();
        _state = State.Placing;
    }

    // ---- UI and input ----

    private void ShowMessage(string message)
    {
        _message = message;
        _messageUntil = Time.time + 1.5f;
    }

    private void UpdateUI()
    {
        _startButton.gameObject.SetActive(_state != State.Playing);
        _startButton.interactable = _targets.Count > 0;
        _undoButton.gameObject.SetActive(_state == State.Placing);
        _clearButton.gameObject.SetActive(_state != State.Playing);

        var message = Time.time < _messageUntil ? _message : null;
        switch (_state)
        {
            case State.Placing when _occlusion.DepthTexture == null:
                _statusText.text = "Move your phone slowly to scan the area...";
                break;
            case State.Placing:
                _statusText.text = (message ?? "Tap surfaces to place targets") + $"\nTargets: {_targets.Count}/{_maxTargets}";
                break;
            case State.Playing:
                _statusText.text = $"Time: {Mathf.CeilToInt(_timeLeft)}   Score: {_score}\n" + (message ?? "Tap to throw!");
                break;
            case State.Finished:
                _statusText.text = $"Time's up! Score: {_score}\n" +
                    (_newBest ? "New best score!" : $"Best: {PlayerPrefs.GetInt(BestScoreKey, 0)}");
                break;
        }
    }

    private static bool TryGetTap(out Vector2 position)
    {
        if (Input.touchCount > 0)
        {
            var touch = Input.GetTouch(0);
            position = touch.position;
            return touch.phase == TouchPhase.Began;
        }

        // Lets you click with the mouse in the Unity Editor.
        position = Input.mousePosition;
        return Application.isEditor && Input.GetMouseButtonDown(0);
    }

    private bool IsOverUI(Vector2 position)
    {
        if (EventSystem.current == null)
        {
            return false;
        }

        _uiHits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, _uiHits);
        return _uiHits.Count > 0;
    }
}
