// Tactile iOS feedback for launcher buttons, toggles and completion notices, and for the in-game haptics.
// Exported by name for STS2Mobile.Platform/DeviceHaptics.cs.
#import <UIKit/UIKit.h>

extern "C" __attribute__((visibility("default"))) void sts2_haptic_impact(int style) {
	dispatch_async(dispatch_get_main_queue(), ^{
		if (style == 0) {
			UISelectionFeedbackGenerator *generator = [[UISelectionFeedbackGenerator alloc] init];
			[generator prepare];
			[generator selectionChanged];
			return;
		}
		UIImpactFeedbackStyle impact = (style == 1) ? UIImpactFeedbackStyleMedium : UIImpactFeedbackStyleLight;
		UIImpactFeedbackGenerator *generator = [[UIImpactFeedbackGenerator alloc] initWithStyle:impact];
		[generator prepare];
		[generator impactOccurred];
	});
}

extern "C" __attribute__((visibility("default"))) void sts2_haptic_notify(int kind) {
	dispatch_async(dispatch_get_main_queue(), ^{
		UINotificationFeedbackType type = UINotificationFeedbackTypeSuccess;
		if (kind == 1) {
			type = UINotificationFeedbackTypeWarning;
		} else if (kind == 2) {
			type = UINotificationFeedbackTypeError;
		}
		UINotificationFeedbackGenerator *generator = [[UINotificationFeedbackGenerator alloc] init];
		[generator prepare];
		[generator notificationOccurred:type];
	});
}

__attribute__((used)) static void *volatile gHapticsExports[] = {
	(void *)&sts2_haptic_impact, (void *)&sts2_haptic_notify
};
