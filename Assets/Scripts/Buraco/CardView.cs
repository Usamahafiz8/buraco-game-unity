using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

namespace Buraco
{
    public class CardView : MonoBehaviour
    {
        [Header("UI")]
        [SerializeField] private RectTransform visualRoot;
        [SerializeField] private Image cardImage;
        [SerializeField] private TMPro.TMP_Text debugLabel;

        [Header("Selection Animation")]
        [SerializeField] private float selectedYOffset = 12f;
        [SerializeField] private float selectedScale = 1.03f;
        [SerializeField] private float animDuration = 0.14f;
        public GameObject SelectionHighlight;

        public GameObject TurnHalo;

        public Card Card { get; private set; }

        private Vector2 visualBasePos;
        private Vector3 visualBaseScale;

        private Tween posTween;
        private Tween scaleTween;

        public void Bind(Card c)
        {
            Card = c;
        }

        private void Awake()
        {
            if (visualRoot == null)
                visualRoot = transform as RectTransform;

            visualBasePos = visualRoot.anchoredPosition;
            visualBaseScale = visualRoot.localScale;
        }

        private void OnEnable()
        {
            if (visualRoot != null)
            {
                posTween?.Kill();
                scaleTween?.Kill();

                visualRoot.anchoredPosition = visualBasePos;
                visualRoot.localScale = visualBaseScale;
            }
        }

        private void OnDisable()
        {
            posTween?.Kill();
            scaleTween?.Kill();
        }

        private void OnDestroy()
        {
            posTween?.Kill();
            scaleTween?.Kill();
        }

        public void SetSprite(Sprite sprite)
        {
            if (cardImage != null)
                cardImage.sprite = sprite;
        }

        public void SetDebugText(string text)
        {
            if (debugLabel != null)
                debugLabel.text = text;
        }

        public void SetSelected(bool isSelected)
        {
            if (visualRoot == null) return;

            posTween?.Kill();
            scaleTween?.Kill();

            Vector2 targetPos = isSelected
                ? visualBasePos + new Vector2(0f, selectedYOffset)
                : visualBasePos;

            Vector3 targetScale = isSelected
                ? visualBaseScale * selectedScale
                : visualBaseScale;

            posTween = visualRoot
                .DOAnchorPos(targetPos, animDuration)
                .SetUpdate(true)
                .SetEase(isSelected ? Ease.OutBack : Ease.OutQuad);

            scaleTween = visualRoot
                .DOScale(targetScale, animDuration)
                .SetUpdate(true)
                .SetEase(isSelected ? Ease.OutBack : Ease.OutQuad);
        }
       

    

    public void SetTurnHalo(bool on)
    {
        if (TurnHalo != null)
            TurnHalo.SetActive(on);
    }

    
    }
}