using UnityEngine;
using UnityEngine.EventSystems;

namespace Buraco
{
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(CanvasGroup))]
    public class HandCardDragDrop : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private RectTransform rt;
        private CanvasGroup cg;

        private SimpleUIController controller;
        private CardView cardView;

        private bool dragging;
        private bool movedEnough;
        private int ownerPlayerIndex = -1;
        private Vector2 beginScreenPos;

        public float ClickCancelDistance = 12f;
        public float PostDragClickBlockTime = 0.06f;

        private float suppressClickUntil;

        public bool IsDragging => dragging;
        public bool ShouldBlockClick => dragging || Time.unscaledTime < suppressClickUntil;

        [Header("Drag Feel")]
        public float DragFollowSpeed = 18f;
        public float DragPositionLag = 0.06f;
        public float MaxSwayAngle = 14f;
        public float SwayStrength = 0.12f;
        public float SwaySmoothSpeed = 14f;
        public float RotationReturnSpeed = 16f;

        private RectTransform animationLayerRect;
        private Vector2 dragTargetPos;
        private Vector2 dragCurrentVelocity;
        private Vector2 lastFramePos;
        private float currentSwayZ;
        private float swayVelocity;

        public void Init(SimpleUIController owner)
        {
            controller = owner;
            cardView = GetComponent<CardView>();
            rt = GetComponent<RectTransform>();
            cg = GetComponent<CanvasGroup>();

            if (cg == null)
                cg = gameObject.AddComponent<CanvasGroup>();

            if (controller != null && controller.AnimationLayer != null)
                animationLayerRect = controller.AnimationLayer as RectTransform;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (controller == null || cardView == null || cardView.Card == null || rt == null)
                return;

            if (!controller.CanStartHandDrag(cardView.Card, out ownerPlayerIndex))
                return;

            dragging = true;
            movedEnough = false;
            beginScreenPos = eventData.position;
            suppressClickUntil = 0f;

            cg.blocksRaycasts = false;
            cg.interactable = false;
            cg.alpha = 0.92f;

            controller.BeginHandDrag(cardView.Card, gameObject, ownerPlayerIndex);

            if (animationLayerRect == null && controller.AnimationLayer != null)
                animationLayerRect = controller.AnimationLayer as RectTransform;

            Vector2 localPoint = Vector2.zero;
            if (animationLayerRect != null)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    animationLayerRect,
                    eventData.position,
                    eventData.pressEventCamera,
                    out localPoint
                );
            }

            dragTargetPos = localPoint;
            lastFramePos = rt.anchoredPosition;
            dragCurrentVelocity = Vector2.zero;
            currentSwayZ = 0f;
            swayVelocity = 0f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!dragging || controller == null || rt == null || cardView == null || cardView.Card == null)
                return;

            if (!movedEnough)
            {
                float dist = Vector2.Distance(beginScreenPos, eventData.position);
                if (dist >= ClickCancelDistance)
                    movedEnough = true;
            }

            if (animationLayerRect == null)
                return;

            Vector2 localPoint;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                animationLayerRect,
                eventData.position,
                eventData.pressEventCamera,
                out localPoint
            );

            dragTargetPos = localPoint;
            controller.UpdateHandDrag(cardView.Card, rt, eventData);
        }

        private void Update()
        {
            if (rt == null)
                return;

            if (dragging)
            {
                float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);

                float smoothTime = Mathf.Max(0.001f, DragPositionLag);
                Vector2 nextPos = Vector2.SmoothDamp(
                    rt.anchoredPosition,
                    dragTargetPos,
                    ref dragCurrentVelocity,
                    smoothTime,
                    DragFollowSpeed * 100f,
                    dt
                );

                rt.anchoredPosition = nextPos;

                float deltaX = nextPos.x - lastFramePos.x;
                float targetSway = Mathf.Clamp(
                    -deltaX / Mathf.Max(0.001f, SwayStrength),
                    -MaxSwayAngle,
                    MaxSwayAngle
                );

                currentSwayZ = Mathf.SmoothDamp(
                    currentSwayZ,
                    targetSway,
                    ref swayVelocity,
                    1f / Mathf.Max(0.01f, SwaySmoothSpeed),
                    Mathf.Infinity,
                    dt
                );

                rt.localRotation = Quaternion.Euler(0f, 0f, currentSwayZ);
                lastFramePos = nextPos;

                controller.UpdateDraggedGroupVisuals(cardView.Card, rt);
            }
            else
            {
                float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);

                currentSwayZ = Mathf.SmoothDamp(
                    currentSwayZ,
                    0f,
                    ref swayVelocity,
                    1f / Mathf.Max(0.01f, RotationReturnSpeed),
                    Mathf.Infinity,
                    dt
                );

                if (Mathf.Abs(currentSwayZ) > 0.01f)
                    rt.localRotation = Quaternion.Euler(0f, 0f, currentSwayZ);
                else
                    rt.localRotation = Quaternion.identity;
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!dragging)
                return;

            bool wasRealDrag = movedEnough;

            dragging = false;

            if (controller != null && cardView != null && cardView.Card != null)
                controller.EndHandDrag(cardView.Card, gameObject, ownerPlayerIndex);

            if (cg != null)
            {
                cg.alpha = 1f;
                cg.blocksRaycasts = true;
                cg.interactable = true;
            }

            suppressClickUntil = wasRealDrag
                ? Time.unscaledTime + PostDragClickBlockTime
                : 0f;

            ownerPlayerIndex = -1;
            movedEnough = false;
            dragCurrentVelocity = Vector2.zero;
        }
    }
}