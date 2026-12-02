
using UnityEngine;
using UnityEngine.XR.Hands;
using System.Collections.Generic;

public class HandGestureSpellInput : MonoBehaviour
{
    [Header("References")]
    public StaffController staff;
    public ForceFieldSpell shieldSpell;

    [Header("Pinch Detection")]
    public float pinchStartDistance = 0.025f;
    public float pinchReleaseDistance = 0.045f;

    private XRHandSubsystem handSubsystem;

    private bool rightPinching;
    private bool leftPinching;
    private bool previousLeftPinching;

    void Start()
    {
        if (staff == null)
            staff = GetComponent<StaffController>();

        if (shieldSpell == null)
            shieldSpell = GetComponent<ForceFieldSpell>();

        FindHandSubsystem();
    }

    void Update()
    {
        if (staff == null)
            return;

        if (handSubsystem == null || !handSubsystem.running)
        {
            FindHandSubsystem();

            if (handSubsystem == null || !handSubsystem.running)
            {
                ReleaseHands();
                return;
            }
        }

        bool rightTracked = GetPinch(
            handSubsystem.rightHand,
            ref rightPinching
        );

        bool leftTracked = GetPinch(
            handSubsystem.leftHand,
            ref leftPinching
        );

        // Right hand controls the selected spell.
        staff.SetCastHeld(rightTracked && rightPinching);

        // Left hand independently controls the shield.
        bool shieldHeld = leftTracked && leftPinching;

        if (shieldSpell != null)
        {
            if (shieldHeld && !previousLeftPinching)
                shieldSpell.OnCastPressed();

            if (shieldHeld)
                shieldSpell.OnCastHeld(Time.deltaTime);

            if (!shieldHeld && previousLeftPinching)
                shieldSpell.OnCastReleased();
        }

        previousLeftPinching = shieldHeld;
    }

    void FindHandSubsystem()
    {
        var subsystems = new List<XRHandSubsystem>();
        SubsystemManager.GetSubsystems(subsystems);

        if (subsystems.Count > 0)
            handSubsystem = subsystems[0];
    }

    bool GetPinch(XRHand hand, ref bool wasPinching)
    {
        if (!hand.isTracked)
        {
            wasPinching = false;
            return false;
        }

        var thumb = hand.GetJoint(XRHandJointID.ThumbTip);
        var index = hand.GetJoint(XRHandJointID.IndexTip);

        if (!thumb.TryGetPose(out Pose thumbPose) ||
            !index.TryGetPose(out Pose indexPose))
        {
            wasPinching = false;
            return false;
        }

        float distance = Vector3.Distance(
            thumbPose.position,
            indexPose.position
        );

        if (!wasPinching && distance < pinchStartDistance)
            wasPinching = true;
        else if (wasPinching && distance > pinchReleaseDistance)
            wasPinching = false;

        return true;
    }

    void ReleaseHands()
    {
        if (staff != null)
            staff.SetCastHeld(false);

        if (shieldSpell != null && previousLeftPinching)
            shieldSpell.OnCastReleased();

        rightPinching = false;
        leftPinching = false;
        previousLeftPinching = false;
    }

    void OnDisable()
    {
        ReleaseHands();
    }
}
