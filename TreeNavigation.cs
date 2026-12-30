using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class TreeNavigation : MonoBehaviour
{
    [SerializeField] private ScrollRect scrollRect;
    [Min(0.05f)] public float minimumZoom = 0.35f;
    [Min(0.05f)] public float maximumZoom = 2f;
    [Min(0.001f)] public float wheelZoomSpeed = 0.12f;
    public bool wheelZoom = true;
    private bool fullscreenMural;
    private float lastHeight;
    private float originalScrollSensitivity;
    private bool sensitivityCaptured;
    private bool middleDragging;
    private Vector2 previousPointer;
    private readonly List<RaycastResult> hits = new List<RaycastResult>();
    private RectTransform Viewport => scrollRect != null
        ? (scrollRect.viewport != null ? scrollRect.viewport : scrollRect.transform as RectTransform) : null;
    private Camera EventCamera
    {
        get
        {
            var canvas = GetComponentInParent<Canvas>();
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }
    }

    public void Configure(ScrollRect target, bool mural = false)
    {
        fullscreenMural |= mural;
        if (scrollRect != target) RestoreSensitivity();
        scrollRect = target;
        if (target == null) return;
        target.horizontal = true;
        target.vertical = !fullscreenMural;
        if (fullscreenMural)
        {
            target.movementType = ScrollRect.MovementType.Clamped;
            if (target.verticalScrollbar) target.verticalScrollbar.gameObject.SetActive(false);
        }
        if (!sensitivityCaptured)
        {
            originalScrollSensitivity = target.scrollSensitivity;
            sensitivityCaptured = true;
        }
        target.scrollSensitivity = (fullscreenMural || wheelZoom) && isActiveAndEnabled ? 0 : originalScrollSensitivity;
        if (fullscreenMural) FitViewport();
    }

    private void OnEnable() { Configure(scrollRect != null ? scrollRect : GetComponent<ScrollRect>()); }
    private void OnDisable() { RestoreSensitivity(); middleDragging = false; }
    private void RestoreSensitivity()
    {
        if (scrollRect != null && sensitivityCaptured) scrollRect.scrollSensitivity = originalScrollSensitivity;
        sensitivityCaptured = false;
    }

    private bool PointerOverTree(Vector2 screenPoint)
    {
        // The mural's scrollbar sits below the viewport but scrolls with the wheel as well.
        var area = fullscreenMural && scrollRect != null ? scrollRect.transform as RectTransform : Viewport;
        if (Viewport == null || !RectTransformUtility.RectangleContainsScreenPoint(area, screenPoint, EventCamera))
            return false;
        if (EventSystem.current == null) return false;
        hits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screenPoint }, hits);
        if (hits.Count == 0) return false;
        var hit = hits[0].gameObject.transform;
        if (fullscreenMural && scrollRect.horizontalScrollbar && hit.IsChildOf(scrollRect.horizontalScrollbar.transform)) return true;
        if (!hit.IsChildOf(Viewport)) return false;
        var nested = hits[0].gameObject.GetComponentInParent<ScrollRect>();
        return !nested || nested == scrollRect;
    }

    private void Update()
    {
        if (scrollRect == null || scrollRect.content == null) return;
        if (fullscreenMural) FitViewport();
        if (Mouse.current == null) return;
        scrollRect.scrollSensitivity = fullscreenMural || wheelZoom ? 0 : originalScrollSensitivity;
        var mouse = Mouse.current;
        Vector2 pointer = mouse.position.ReadValue();
        float wheelDelta = mouse.scroll.ReadValue().y;
        bool overTree = (Mathf.Abs(wheelDelta) > 0.01f || mouse.middleButton.wasPressedThisFrame) && PointerOverTree(pointer);
        if (fullscreenMural && overTree && Mathf.Abs(wheelDelta) > 0.01f)
        {
            scrollRect.StopMovement();
            var content = scrollRect.content;
            float steps = Mathf.Abs(wheelDelta) >= 10 ? wheelDelta / 120f : wheelDelta;
            content.anchoredPosition += Vector2.right * (steps * 540f * content.localScale.x);
            ClampToViewport();
        }
        if (!fullscreenMural && wheelZoom && overTree && !mouse.leftButton.isPressed && !mouse.middleButton.isPressed)
        {
            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f)
                SetZoom(scrollRect.content.localScale.x * Mathf.Exp(Mathf.Sign(wheel) * wheelZoomSpeed), pointer);
        }
        if (mouse.middleButton.wasPressedThisFrame && overTree)
        {
            middleDragging = true;
            previousPointer = pointer;
            scrollRect.StopMovement();
        }
        if (!mouse.middleButton.isPressed) middleDragging = false;
        if (middleDragging)
        {
            var parent = scrollRect.content.parent as RectTransform;
            if (parent != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer, EventCamera, out var current) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, previousPointer, EventCamera, out var previous))
            {
                Vector2 delta = current - previous;
                scrollRect.content.anchoredPosition += fullscreenMural ? new Vector2(delta.x,0) : delta;
                ClampToViewport();
            }
            previousPointer = pointer;
        }
    }

    private void LateUpdate() { if (fullscreenMural) ClampToViewport(); }

    private void FitViewport()
    {
        if (!Viewport || !scrollRect.content) return;
        float height = Viewport.rect.height;
        if (height <= 0 || Mathf.Approximately(height,lastHeight)) return;
        var content = scrollRect.content;
        float x = content.anchoredPosition.x / Mathf.Max(0.001f,content.localScale.x);
        float scale = height / TreePanorama.LogicalHeight;
        content.localScale = new Vector3(scale,scale,1);
        content.anchoredPosition = new Vector2(x*scale,0);
        lastHeight = height;
        ClampToViewport();
    }

    public void SetZoom(float value, Vector2 screenPoint)
    {
        if (fullscreenMural) return;
        if (scrollRect == null || scrollRect.content == null) return;
        var content = scrollRect.content;
        var parent = content.parent as RectTransform;
        if (parent == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(content, screenPoint, EventCamera, out var point)) return;
        Vector3 before = parent.InverseTransformPoint(content.TransformPoint(point));
        float zoom = Mathf.Clamp(value, Mathf.Max(0.05f, minimumZoom), Mathf.Max(minimumZoom, maximumZoom));
        content.localScale = new Vector3(zoom, zoom, 1);
        Vector3 after = parent.InverseTransformPoint(content.TransformPoint(point));
        scrollRect.StopMovement();
        content.anchoredPosition += (Vector2)(before - after);
        ClampToViewport();
    }

    public void ZoomIn() { ZoomFromCenter(1.2f); }
    public void ZoomOut() { ZoomFromCenter(1 / 1.2f); }
    private void ZoomFromCenter(float factor)
    {
        if (Viewport != null && scrollRect.content != null)
            SetZoom(scrollRect.content.localScale.x * factor,
                RectTransformUtility.WorldToScreenPoint(EventCamera, Viewport.TransformPoint(Viewport.rect.center)));
    }

    public void ResetView()
    {
        if (scrollRect == null || scrollRect.content == null) return;
        ZoomFromCenter(Mathf.Clamp(1, minimumZoom, maximumZoom) / scrollRect.content.localScale.x);
        scrollRect.StopMovement();
        scrollRect.horizontalNormalizedPosition = 0;
        if (!fullscreenMural) scrollRect.verticalNormalizedPosition = 1;
        ClampToViewport();
    }

    public void Focus(RectTransform node)
    {
        if (node == null || Viewport == null || scrollRect.content == null) return;
        FocusPoint(node.TransformPoint(node.rect.center));
    }

    public void FocusPoint(Vector3 worldPoint)
    {
        if (Viewport == null || scrollRect.content == null) return;
        var parent = scrollRect.content.parent as RectTransform;
        if (parent == null) return;
        scrollRect.StopMovement();
        Vector3 center = parent.InverseTransformPoint(Viewport.TransformPoint(Viewport.rect.center));
        Vector3 target = parent.InverseTransformPoint(worldPoint);
        scrollRect.content.anchoredPosition += (Vector2)(center - target);
        ClampToViewport();
    }

    private void ClampToViewport()
    {
        if (Viewport == null || scrollRect.content == null) return;
        if (fullscreenMural)
        {
            var content = scrollRect.content;
            float width = Mathf.Max(0, content.rect.width * content.localScale.x - Viewport.rect.width);
            var position = content.anchoredPosition;
            var clamped = new Vector2(Mathf.Clamp(position.x,-width,0),0);
            if (position != clamped) content.anchoredPosition = clamped;
            return;
        }
        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(Viewport, scrollRect.content);
        Rect view = Viewport.rect;
        Vector2 delta = Vector2.zero;
        delta.x = bounds.size.x <= view.width ? view.center.x - bounds.center.x
            : bounds.min.x > view.xMin ? view.xMin - bounds.min.x
            : bounds.max.x < view.xMax ? view.xMax - bounds.max.x : 0;
        delta.y = bounds.size.y <= view.height ? view.center.y - bounds.center.y
            : bounds.min.y > view.yMin ? view.yMin - bounds.min.y
            : bounds.max.y < view.yMax ? view.yMax - bounds.max.y : 0;
        var parent = scrollRect.content.parent;
        scrollRect.content.anchoredPosition += (Vector2)parent.InverseTransformVector(Viewport.TransformVector(delta));
    }
}