using System;
using UnityEngine;


namespace CardGame.TestCase
{
    // We're gonna have a set of classes mostly serialized

    [Serializable]
    public class CustomAnimationData
    {
        [Tooltip("The animation curve, gives you a full freedom for controlling the lerped behaviour of the object whose getting animated")]
        public AnimationCurve Curve;

        [Tooltip("In how much time do you wish the object to complete the animation with the curved effects of course")]
        public float DesiredDuration = 2.0f;

        [Tooltip("Give it an initial position")]
        public Vector3 StartingPoint;

        [Tooltip("Give it a final position")]
        public Vector3 EndingPoint;


        [Tooltip("Alternate of animation curve, it the curves don't give you the desired result then use this with a different API")]
        public float SlowDownStrength = 1.0f;

        public ScalingData DataForScaling;
        public RotationData DataForRotation;

    }

    // Sub models
    [Serializable]
    public class RotationData
    {
        public enum RotationAxis
        {
            X,
            Y,
            Z
        }

        // Define the axis of rotation (X, Y, or Z)
        public RotationAxis axis;

        // Define the amount of rotation (e.g., 90, 180, 270, 360)
        public float angle;

        //public float RotationDuration = 1.0f;
    }

    [Serializable]
    public class ScalingData
    {
        public Vector2 InitialSize = new Vector2(100f, 100f);
        public Vector2 FinalSize = new Vector2(100f, 100f);
    }
}


[System.Serializable]
public class BuracoCardAnimationData
{
    public CardAnimationType AnimationType;

    [Header("Movement")]
    public AnimationCurve MovementCurve;
    public float MoveDuration;

    [Header("Wobble")]
    public bool EnableWobble;
    public float WobbleAtPercent;
    public float WobbleAmplitude;
    public float WobbleFrequency;
    public float WobbleDuration;

    [Header("Flip")]
    public bool EnableFlip;
    public float FlipAtPercent;
    public float FlipDuration;

    [Header("Shake")]
    public bool EnableShake;
    public float ShakeAtPercent;
    public float ShakeAmplitude;
    public float ShakeFrequency;
    public float ShakeDuration;

    [Header("Scale")]
    public bool EnableScale;
    public float ScaleAtPercent;
    public Vector3 ScalePeak;
    public float ScaleDuration;
    public AnimationCurve ScaleCurve;

    [Header("Hot Rotation")]
    public bool EnableHotRotation;
    public float HotRotationAtPercent;
    public float HotRotationDuration;
    public Vector3 HotRotationAxis;
    public float HotRotationSpeed;
    public float HotRotationDamping = 1f;  // 1 = full speed, 0.5 = half, 0.1 = very slow
    public AnimationCurve HotRotationCurve;
}