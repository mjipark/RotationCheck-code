// SnapRotator.cs
// Yaw snap rotation with two acceleration profiles, for the CSE4330 project
// "Linear vs. spring snap rotation" (Park Minji).
// Written with AI assistance (Claude); disclosed in the report.
//
// One stick flick turns the camera rig by snapAngleDeg over durationSec.
// The two profiles share the same angle and duration, so they have the
// same mean angular velocity; only where the acceleration sits differs.
//
//   Linear (bang-bang): constant acceleration for the first T/2, constant
//   deceleration for the second T/2. Peak |accel| = 4*theta/T^2
//   (90 deg, 0.5 s -> 1440 deg/s^2).
//     f(s) = 2 s^2            for s <= 0.5
//     f(s) = 1 - 2 (1 - s)^2  for s >  0.5
//
//   Spring (critically damped, damping ratio 1): the step response of a
//   2nd-order low-pass filter. Starts hard, settles without overshoot.
//     f(s) = 1 - (1 + k s) e^(-k s),  k = 6.64 so that f(1) = 0.99
//   Peak |accel| = k^2 * theta / T^2 at s = 0 (90 deg, 0.5 s -> ~15900 deg/s^2).
//   The last 1% (~0.6 deg) is closed at s = 1 so both profiles end at
//   exactly snapAngleDeg.
//
// Progress is computed analytically from elapsed time, never integrated
// frame by frame, so the motion does not depend on the frame rate.

using System;
using UnityEngine;
using UnityEngine.InputSystem;

public enum RotationProfile { Linear, Spring }

public class SnapRotator : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Root of the camera rig, e.g. [BuildingBlock] Camera Rig.")]
    public Transform rig;
    [Tooltip("CenterEyeAnchor. The rig turns about the vertical line through it, so the head does not slide sideways.")]
    public Transform centerEye;

    [Header("Rotation")]
    public RotationProfile profile = RotationProfile.Linear;
    public float snapAngleDeg = 90f;
    public float durationSec = 0.5f;
    [Tooltip("Spring stiffness in units of 1/T. 6.64 reaches 99% of the angle at s = 1.")]
    public float springK = 6.64f;

    [Header("Input")]
    public OVRInput.Controller controller = OVRInput.Controller.LTouch;
    [Tooltip("|stick x| must cross this to start a snap.")]
    public float pressThreshold = 0.7f;
    [Tooltip("|stick x| must fall below this before the next snap can start.")]
    public float releaseThreshold = 0.3f;
    [Tooltip("Off while the experiment is not running.")]
    public bool inputEnabled = true;
    [Tooltip("0 = either way. +1 / -1 = only that direction starts a snap; a push the other way is reported by InputRejected (WA4 cued task).")]
    public int allowedDirection = 0;

    public bool IsRotating { get; private set; }

    /// <summary>Raised when a snap starts. Argument: direction, +1 right, -1 left.</summary>
    public event Action<int> RotationStarted;
    /// <summary>Raised when a snap ends. Arguments: direction, elapsed seconds, frames rendered.</summary>
    public event Action<int, float, int> RotationFinished;
    /// <summary>Raised when the stick is pushed against allowedDirection. Argument: the pushed direction.</summary>
    public event Action<int> InputRejected;

    bool armed = true;
    float startTime;
    int direction;
    float appliedDeg;
    int frames;

    void Awake()
    {
        // Keep the rig level: any pitch/roll stored in the scene would tilt the whole world in the headset.
        if (rig != null) rig.rotation = Quaternion.Euler(0f, rig.eulerAngles.y, 0f);
    }

    void Update()
    {
        if (IsRotating)
        {
            Step();
            return;
        }

        float x = ReadStickX();
        if (armed && inputEnabled && Mathf.Abs(x) >= pressThreshold)
        {
            int dir = x > 0f ? 1 : -1;
            if (allowedDirection != 0 && dir != allowedDirection) InputRejected?.Invoke(dir);
            else Begin(dir);
            armed = false;               // inputs during the snap are ignored; one report per push
        }
        else if (!armed && Mathf.Abs(x) <= releaseThreshold)
        {
            armed = true;                // stick returned to centre
        }
    }

    float ReadStickX()
    {
        // Keyboard fallback for the Meta XR Simulator / editor.
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.leftArrowKey.isPressed) return -1f;
            if (kb.rightArrowKey.isPressed) return 1f;
        }
        return OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, controller).x;
    }

    void Begin(int dir)
    {
        direction = dir;
        startTime = Time.time;
        appliedDeg = 0f;
        frames = 0;
        IsRotating = true;
        RotationStarted?.Invoke(dir);
    }

    void Step()
    {
        frames++;
        float s = Mathf.Clamp01((Time.time - startTime) / durationSec);
        float targetDeg = direction * snapAngleDeg * Progress(s);
        float delta = targetDeg - appliedDeg;   // only what has not been applied yet
        rig.RotateAround(centerEye.position, Vector3.up, delta);
        appliedDeg = targetDeg;

        if (s >= 1f)
        {
            IsRotating = false;
            RotationFinished?.Invoke(direction, Time.time - startTime, frames);
        }
    }

    /// <summary>Fraction of the snap angle reached at normalised time s in [0, 1].</summary>
    public float Progress(float s)
    {
        if (s <= 0f) return 0f;
        if (s >= 1f) return 1f;
        switch (profile)
        {
            case RotationProfile.Linear:
                return s <= 0.5f ? 2f * s * s : 1f - 2f * (1f - s) * (1f - s);
            case RotationProfile.Spring:
                float ks = springK * s;
                return 1f - (1f + ks) * Mathf.Exp(-ks);
            default:
                return s;
        }
    }
}
