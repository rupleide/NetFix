using System.Windows;
using System.Windows.Media.Animation;

namespace NetFix.Services;

public static class Motion
{
    private const double InstantSpeed = 100;

    public static void MakeTransitionsInstant()
    {
        Type[] transitionTypes =
        [
            typeof(DoubleAnimation), typeof(DoubleAnimationUsingKeyFrames),
            typeof(ColorAnimation), typeof(ColorAnimationUsingKeyFrames),
            typeof(ThicknessAnimation), typeof(ThicknessAnimationUsingKeyFrames)
        ];
        foreach (var type in transitionTypes)
            Timeline.SpeedRatioProperty.OverrideMetadata(type, new PropertyMetadata(InstantSpeed));
    }
}
