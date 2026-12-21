#if ANDROID
using Android.Content;
using Android.Views;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Border platform view that drives the native press ripple. MAUI's gesture pipeline consumes
/// the touch stream before <see cref="View.OnTouchEvent"/> can reach the pressed state, so the
/// framework never activates <c>?attr/selectableItemBackground</c> on its own. This view sets
/// <see cref="View.Pressed"/> (and the ripple hotspot, in physical pixels) at the top of
/// <see cref="View.DispatchTouchEvent"/> — before the gesture listener decides anything — and
/// clears it on up/cancel. Scroll interception still works: a parent ScrollView that steals the
/// drag delivers ACTION_CANCEL, which releases the press exactly like a native row.
/// </summary>
public sealed class RippleContentViewGroup : ContentViewGroup
{
    public RippleContentViewGroup(Context context)
        : base(context)
    {
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e is not null)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (Foreground is global::Android.Graphics.Drawables.RippleDrawable ripple)
                    {
                        ripple.SetHotspot(e.GetX(), e.GetY());
                    }

                    Pressed = true;
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    Pressed = false;
                    break;
            }
        }

        return base.DispatchTouchEvent(e);
    }
}

/// <summary>
/// Drop-in <see cref="BorderHandler"/> whose platform view is <see cref="RippleContentViewGroup"/>.
/// All border rendering (background, stroke, shape) is inherited unchanged — only the touch
/// dispatch gains the pressed-state drive.
/// </summary>
public sealed class RippleBorderHandler : BorderHandler
{
    protected override ContentViewGroup CreatePlatformView()
    {
        var view = new RippleContentViewGroup(Context)
        {
            CrossPlatformLayout = VirtualView,
        };
        view.SetLayerType(LayerType.Hardware, null);
        return view;
    }
}
#endif
