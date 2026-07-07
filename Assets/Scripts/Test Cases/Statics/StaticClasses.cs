using System;
using CardGame.TestCase;
using Cysharp.Threading.Tasks;
using UnityEngine;

public static class GameplayAnimation
{
    public static async UniTask Animate(
    CustomAnimationData customAnimationData,
    Transform targetObject,
    Action<float> animationCallacbk)
{
    if (customAnimationData == null || targetObject == null)
        return;

    float desiredDuration = Mathf.Max(0.0001f, customAnimationData.DesiredDuration);
    float timer = 0f;

    Vector3 startPosition = customAnimationData.StartingPoint;
    Vector3 endPosition = customAnimationData.EndingPoint;

    Quaternion initialRotation = targetObject.rotation;
    Quaternion finalRotation = initialRotation;

    RectTransform rectTarget = targetObject as RectTransform;

    Vector2 initialSize = rectTarget != null ? rectTarget.sizeDelta : Vector2.zero;
    Vector2 finalSize = initialSize;

    bool hasRotation = customAnimationData.DataForRotation != null;
    bool hasSizing = customAnimationData.DataForScaling != null && rectTarget != null;

    if (hasRotation)
    {
        Vector3 rotationAmount = GetRotationAmount(customAnimationData.DataForRotation, 1f);
        finalRotation = Quaternion.Euler(initialRotation.eulerAngles + rotationAmount);
    }

    if (hasSizing)
    {
        initialSize = customAnimationData.DataForScaling.InitialSize;
        finalSize = customAnimationData.DataForScaling.FinalSize;

        rectTarget.sizeDelta = initialSize;
        rectTarget.localScale = Vector3.one;
    }

    while (timer < desiredDuration)
    {
        float t = timer / desiredDuration;
        float eased = t;

        if (customAnimationData.Curve != null && customAnimationData.Curve.length > 0)
            eased = customAnimationData.Curve.Evaluate(t);

        targetObject.position = Vector3.LerpUnclamped(startPosition, endPosition, eased);

        if (hasRotation)
            targetObject.rotation = Quaternion.SlerpUnclamped(initialRotation, finalRotation, eased);

        if (hasSizing)
        {
            rectTarget.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, eased);
            rectTarget.localScale = Vector3.one;
        }

        animationCallacbk?.Invoke(eased);

        timer += Time.unscaledDeltaTime;
        await UniTask.Yield(PlayerLoopTiming.Update);
    }

    targetObject.position = endPosition;

    if (hasRotation)
        targetObject.rotation = finalRotation;

    if (hasSizing)
    {
        rectTarget.sizeDelta = finalSize;
        rectTarget.localScale = Vector3.one;
    }

    animationCallacbk?.Invoke(1f);
}

    private static Vector3 GetRotationAmount(RotationData rotationData, float per)
    {
        if (rotationData == null)
            return Vector3.zero;

        float rotationAmount = rotationData.angle * per;

        return rotationData.axis switch
        {
            RotationData.RotationAxis.X => new Vector3(rotationAmount, 0f, 0f),
            RotationData.RotationAxis.Y => new Vector3(0f, rotationAmount, 0f),
            RotationData.RotationAxis.Z => new Vector3(0f, 0f, rotationAmount),
            _ => Vector3.zero
        };
    }
}