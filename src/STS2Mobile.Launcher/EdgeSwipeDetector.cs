namespace STS2Mobile.Launcher;

/// <summary>
/// Recognizes an iOS left-edge swipe-back gesture in canvas coordinates while rejecting vertical scrolls,
/// mid-screen drags and multi-touch gestures.
/// </summary>
public sealed class EdgeSwipeDetector
{
    public const float DefaultEdgeWidth = 96f;
    public const float DefaultTriggerDistance = 180f;
    public const float DefaultMaxVerticalDrift = 120f;
    public const float DefaultHorizontalRatio = 1.5f;

    private readonly float _edgeWidth;
    private readonly float _triggerDistance;
    private readonly float _maxVerticalDrift;
    private readonly float _horizontalRatio;

    private bool _tracking;
    private float _startX;
    private float _startY;

    public EdgeSwipeDetector(
        float edgeWidth = DefaultEdgeWidth,
        float triggerDistance = DefaultTriggerDistance,
        float maxVerticalDrift = DefaultMaxVerticalDrift,
        float horizontalRatio = DefaultHorizontalRatio)
    {
        _edgeWidth = edgeWidth;
        _triggerDistance = triggerDistance;
        _maxVerticalDrift = maxVerticalDrift;
        _horizontalRatio = horizontalRatio;
    }

    public void Reset() => _tracking = false;

    public void OnTouchDown(int fingerIndex, float x, float y, float leftSafeInset = 0f)
    {
        if (fingerIndex != 0)
        {
            _tracking = false;
            return;
        }
        float edgeLimit = MathF.Max(0f, leftSafeInset) + _edgeWidth;
        _tracking = x <= edgeLimit;
        _startX = x;
        _startY = y;
    }

    public void OnDrag(int fingerIndex, float x, float y)
    {
        if (!_tracking || fingerIndex != 0) return;
        float dx = x - _startX;
        float dy = MathF.Abs(y - _startY);
        if (dy > _maxVerticalDrift && dy > dx)
            _tracking = false;
    }

    public bool OnTouchUp(int fingerIndex, float x, float y)
    {
        if (!_tracking || fingerIndex != 0) return false;
        _tracking = false;
        float dx = x - _startX;
        float dy = MathF.Abs(y - _startY);
        return dx >= _triggerDistance && dx >= dy * _horizontalRatio;
    }
}
