// Reads iOS System Appearance (Light vs. Dark) and applies an optional Light/Dark override
// to the app's UIKit windows so native chrome, pickers and the setup overlay match the launcher.
// Exported by name for STS2Mobile.Platform/DeviceAppearance.cs.
#include <atomic>
#import <UIKit/UIKit.h>

static std::atomic<int> gOverrideMode{0}; // 0 = System, 1 = Light, 2 = Dark
static std::atomic<int> gLastSystemDark{0};

extern "C" void sts2_overlay_set_appearance(int mode);

static UIUserInterfaceStyle STS2StyleForMode(int mode) {
	if (mode == 1) {
		return UIUserInterfaceStyleLight;
	}
	if (mode == 2) {
		return UIUserInterfaceStyleDark;
	}
	return UIUserInterfaceStyleUnspecified;
}

static UIUserInterfaceStyle STS2SystemInterfaceStyle(void) {
	// UIWindowScene.traitCollection reflects the system appearance even when a window sets overrideUserInterfaceStyle.
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		UIUserInterfaceStyle style = ((UIWindowScene *)scene).traitCollection.userInterfaceStyle;
		if (style != UIUserInterfaceStyleUnspecified) {
			return style;
		}
	}
	return UIScreen.mainScreen.traitCollection.userInterfaceStyle;
}

static void STS2ApplyOverrideOnMain(int mode) {
	UIUserInterfaceStyle style = STS2StyleForMode(mode);
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (window.overrideUserInterfaceStyle != style) {
				window.overrideUserInterfaceStyle = style;
			}
		}
	}
	id<UIApplicationDelegate> delegate = UIApplication.sharedApplication.delegate;
	if ([delegate respondsToSelector:@selector(window)]) {
		UIWindow *window = delegate.window;
		if (window && window.overrideUserInterfaceStyle != style) {
			window.overrideUserInterfaceStyle = style;
		}
	}
	sts2_overlay_set_appearance(mode);
}

// 1 when iOS System Appearance is Dark, 0 when Light (or unspecified).
extern "C" __attribute__((visibility("default"))) int sts2_appearance_system_is_dark(void) {
	if ([NSThread isMainThread]) {
		int dark = STS2SystemInterfaceStyle() == UIUserInterfaceStyleDark ? 1 : 0;
		gLastSystemDark.store(dark, std::memory_order_relaxed);
		return dark;
	}
	return gLastSystemDark.load(std::memory_order_relaxed);
}

// 0 = System, 1 = Light, 2 = Dark. Applies overrideUserInterfaceStyle to app windows and the setup overlay.
extern "C" __attribute__((visibility("default"))) void sts2_appearance_set_override(int mode) {
	int normalized = (mode == 1 || mode == 2) ? mode : 0;
	gOverrideMode.store(normalized, std::memory_order_release);
	if ([NSThread isMainThread]) {
		STS2ApplyOverrideOnMain(gOverrideMode.load(std::memory_order_acquire));
	} else {
		dispatch_async(dispatch_get_main_queue(), ^{
			STS2ApplyOverrideOnMain(gOverrideMode.load(std::memory_order_acquire));
		});
	}
}

// Returns the active appearance override mode (0 = System, 1 = Light, 2 = Dark).
extern "C" __attribute__((visibility("default"))) int sts2_appearance_override(void) {
	return gOverrideMode.load(std::memory_order_acquire);
}

// Holding the functions here keeps the linker from removing them: nothing in the app calls them
// directly, the managed host finds them by name.
__attribute__((used)) static void *volatile gAppearanceExports[] = {
	(void *)&sts2_appearance_system_is_dark, (void *)&sts2_appearance_set_override, (void *)&sts2_appearance_override
};
