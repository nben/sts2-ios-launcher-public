// Keeps the app the way up the managed side asked for: the launcher in portrait, the game in landscape or, when the player
// chose Start in Portrait, in portrait.
//
// The exported Info.plist lists portrait and both landscapes, and the engine's view controller allows them all, so this file decides.
// On a physical iPhone iOS can lay a landscape-only app out as 1125 x 2436 at launch and again after app switches, so
// a declaration alone is not enough. This answers on the one level the engine leaves unanswered (the app delegate) and, whenever the
// active scene is found the other way up, asks iOS to turn it.
//
// The managed host (STS2Mobile.Platform/ScreenOrientation.cs) calls sts2_orientation_set by name, on the main thread.
#import <UIKit/UIKit.h>
#import <objc/runtime.h>

static NSString *const kEngineDelegateClass = @"GDTApplicationDelegate";
static NSString *const kEngineViewControllerClass = @"GDTViewController";

// The launcher comes first, so the app starts in portrait with iOS edge gestures left alone.
static UIInterfaceOrientationMask gMask = UIInterfaceOrientationMaskPortrait;
static BOOL gInGame = NO;
static BOOL gFullScreen = NO;
static CGRect gFittedSourceBounds = CGRectZero;
static CGRect gFittedTargetFrame = CGRectZero;

static UIInterfaceOrientationMask STS2SupportedOrientations(id self, SEL _cmd, UIApplication *application, UIWindow *window) {
	return gMask;
}

static BOOL STS2SceneIsTheWayAsked(UIWindowScene *scene) {
	CGSize size = scene.coordinateSpace.bounds.size;
	if (gMask == UIInterfaceOrientationMaskLandscape) {
		return UIInterfaceOrientationIsLandscape(scene.interfaceOrientation) && size.width >= size.height;
	}
	return UIInterfaceOrientationIsPortrait(scene.interfaceOrientation) && size.height >= size.width;
}

// Cards are dragged up from the bottom edge, which is also the iOS gesture for leaving an app. While the game is up (in
// landscape or in portrait), every edge is held back: a first swipe goes to the game and only a second one leaves. The engine
// answers this from a project setting, but on a phone a single swipe would still leave the game, so the answer is given here and iOS
// is asked to read it again whenever it may have read the old one. The launcher leaves the gestures to iOS.
static UIRectEdge STS2DeferredEdges(id self, SEL _cmd) {
	return gInGame ? UIRectEdgeAll : UIRectEdgeNone;
}

// The home indicator stays visible: with it hidden, iOS does not hold the bottom edge back.
static BOOL STS2HidesHomeIndicator(id self, SEL _cmd) {
	return NO;
}

static void STS2RefreshSystemGestures(void) {
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			UIViewController *controller = window.rootViewController;
			[controller setNeedsUpdateOfScreenEdgesDeferringSystemGestures];
			[controller setNeedsUpdateOfHomeIndicatorAutoHidden];
		}
	}
}

#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
// Asks for the wanted orientation while the app is in front and a scene is laid out the other way.
static void STS2KeepOrientation(void) {
	UIApplication *application = UIApplication.sharedApplication;
	if (application.applicationState != UIApplicationStateActive) {
		return;
	}
	for (UIScene *scene in application.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		UIWindowScene *windowScene = (UIWindowScene *)scene;
		if (STS2SceneIsTheWayAsked(windowScene)) {
			continue;
		}
		if (@available(iOS 16.0, *)) {
			for (UIWindow *window in windowScene.windows) {
				[window.rootViewController setNeedsUpdateOfSupportedInterfaceOrientations];
			}
			UIWindowSceneGeometryPreferencesIOS *preferences = [[UIWindowSceneGeometryPreferencesIOS alloc] initWithInterfaceOrientations:gMask];
			[windowScene requestGeometryUpdateWithPreferences:preferences
										 errorHandler:^(NSError *error) {
											 NSLog(@"Orientation request refused: %@", error);
										 }];
		} else {
			[UIViewController attemptRotationToDeviceOrientation];
		}
	}
}
#pragma clang diagnostic pop

static UIWindow *STS2DelegateWindow(void) {
	id<UIApplicationDelegate> delegate = UIApplication.sharedApplication.delegate;
	return [delegate respondsToSelector:@selector(window)] ? delegate.window : nil;
}

static BOOL STS2IsWindowFittedForSafeEdges(UIWindow *window) {
	if (!window || !window.windowScene || CGRectIsEmpty(gFittedSourceBounds)) return NO;
	return CGRectEqualToRect(window.frame, gFittedTargetFrame) &&
		CGRectEqualToRect(window.windowScene.coordinateSpace.bounds, gFittedSourceBounds);
}

// Godot centres its letterbox. On a display with a camera on one edge the game and its
// touch coordinates need the same offset in portrait and Safe Area landscape. The launcher
// and Full Screen landscape keep the full scene bounds.
extern "C" void STS2FitWindowForSafeEdges(UIWindow *window) {
	if (!window || !window.windowScene) return;
	CGRect bounds = window.windowScene.coordinateSpace.bounds;
	if (CGRectIsEmpty(bounds)) return;
	BOOL portrait = bounds.size.height > bounds.size.width && gMask == UIInterfaceOrientationMaskPortrait;
	BOOL safeLandscape = bounds.size.width >= bounds.size.height && gMask == UIInterfaceOrientationMaskLandscape && !gFullScreen;
	if (!gInGame || (!portrait && !safeLandscape)) {
		gFittedSourceBounds = CGRectZero;
		gFittedTargetFrame = CGRectZero;
		if (!CGRectEqualToRect(window.frame, bounds)) window.frame = bounds;
		return;
	}
	if (STS2IsWindowFittedForSafeEdges(window)) return;
	if (!CGRectEqualToRect(window.frame, bounds)) {
		gFittedSourceBounds = CGRectZero;
		gFittedTargetFrame = CGRectZero;
		window.frame = bounds;
		[window layoutIfNeeded];
	}
	UIEdgeInsets insets = window.safeAreaInsets;
	if ((insets.left > 0) == (insets.right > 0)) return;
	CGRect target = bounds;
	target.origin.x += insets.left;
	target.size.width -= insets.left + insets.right;
	if (target.size.width >= 200) {
		gFittedSourceBounds = bounds;
		gFittedTargetFrame = target;
		window.frame = target;
	}
}

// 1 for landscape, 0 for portrait. Takes effect at once, and is kept from then on.
extern "C" __attribute__((visibility("default"))) void sts2_orientation_set(int landscape) {
	gMask = landscape ? UIInterfaceOrientationMaskLandscape : UIInterfaceOrientationMaskPortrait;
	STS2FitWindowForSafeEdges(STS2DelegateWindow());
	STS2KeepOrientation();
	STS2RefreshSystemGestures();
}

// 1 for Full Screen landscape, 0 for Safe Area landscape. Restores or fits one-sided camera windows immediately.
extern "C" __attribute__((visibility("default"))) void sts2_screen_fit_set(int fullScreen) {
	gFullScreen = fullScreen != 0;
	if ([NSThread isMainThread]) STS2FitWindowForSafeEdges(STS2DelegateWindow());
	dispatch_async(dispatch_get_main_queue(), ^{
		STS2FitWindowForSafeEdges(STS2DelegateWindow());
	});
}

// 1 while the game is running (so bottom-edge card drags defer the home gesture in both orientations), 0 in the launcher.
extern "C" __attribute__((visibility("default"))) void sts2_defer_edges_set(int defer) {
	gInGame = defer != 0;
	STS2FitWindowForSafeEdges(STS2DelegateWindow());
	STS2RefreshSystemGestures();
}

// What iOS is told about the edge gestures, for the game's log: the key window's root controller, the edges it holds back
// (15 is all four) and whether it hides the home indicator. Called on the main thread; the text lasts until the next call.
extern "C" __attribute__((visibility("default"))) const char *sts2_gestures_state(void) {
	static char text[160];
	UIViewController *controller = nil;
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (window.isKeyWindow) {
				controller = window.rootViewController;
			}
		}
	}
	if (!controller) {
		snprintf(text, sizeof text, "no key window");
		return text;
	}
	snprintf(text, sizeof text, "controller %s, deferred edges %lu, home indicator hidden %d",
			 class_getName(object_getClass(controller)), (unsigned long)controller.preferredScreenEdgesDeferringSystemGestures,
			 (int)controller.prefersHomeIndicatorAutoHidden);
	return text;
}

// A notch can briefly disappear from the safe area during rotation or a system sheet.
static double gLastLandscapeSideInset = 0;
static double gLastPortraitTopInset = 0;
static double gLastPortraitNotchInset = 0;

static void STS2CheckDisplaySize(UIWindow *window) {
	static CGSize lastSize;
	CGSize size = window.windowScene.coordinateSpace.bounds.size;
	if (size.width < 200 || size.height < 200) return;
	CGSize normalized = CGSizeMake(MIN(size.width, size.height), MAX(size.width, size.height));
	if (!CGSizeEqualToSize(lastSize, normalized)) {
		// Rotation can briefly clear the insets. A different display can have no cutout at all.
		lastSize = normalized;
		gLastLandscapeSideInset = gLastPortraitTopInset = gLastPortraitNotchInset = 0;
	}
}

static BOOL STS2IsPhoneIdiom(void) {
	return UIDevice.currentDevice.userInterfaceIdiom == UIUserInterfaceIdiomPhone;
}

static BOOL STS2HasOnlyHomeInset(UIView *view, CGSize size) {
	UIEdgeInsets safe = view.safeAreaInsets;
	CGRect guide = view.safeAreaLayoutGuide.layoutFrame;
	return CGSizeEqualToSize(view.bounds.size, size) && safe.top == 0 && safe.left == 0 && safe.right == 0 &&
			safe.bottom > 0 && CGRectGetMinY(guide) == 0 && guide.size.width == size.width;
}

// During rotation the window and view can disagree for a frame. Once they agree, another
// window's camera inset must not displace the game on a display with only a Home indicator.
static BOOL STS2HasClearEdges(UIWindow *window) {
	CGSize size = window.windowScene.coordinateSpace.bounds.size;
	return window.isKeyWindow && !window.hidden && STS2HasOnlyHomeInset(window, size) &&
			STS2HasOnlyHomeInset(window.rootViewController.viewIfLoaded, size);
}

static double STS2SideInsetFromRect(CGRect bounds, UIEdgeInsets insets, CGRect guide, BOOL allowUnrotatedFallback) {
	CGFloat width = bounds.size.width;
	if (width < 200 || bounds.size.height < 200) {
		return 0;
	}
	double inset = MAX(insets.left, insets.right) / width;
	if (!CGRectIsEmpty(guide) && guide.size.width > 0 && guide.size.height > 0 &&
	    CGRectGetMinX(guide) >= CGRectGetMinX(bounds) - 0.5 &&
	    CGRectGetMaxX(guide) <= CGRectGetMaxX(bounds) + 0.5) {
		double guideLeft = MAX(0.0, CGRectGetMinX(guide) - CGRectGetMinX(bounds));
		double guideRight = MAX(0.0, CGRectGetMaxX(bounds) - CGRectGetMaxX(guide));
		double guideInset = MAX(guideLeft, guideRight) / width;
		if (guideInset > inset) {
			inset = guideInset;
		}
	}
	// Programmatic landscape rotation via requestGeometryUpdateWithPreferences: can rotate window and
	// view bounds while leaving safeAreaInsets in portrait orientation (top=44..62, left=0, right=0).
	// On a phone with the status bar hidden, a >= 30 pt top inset in landscape is the unrotated notch
	// or Dynamic Island inset whose point depth equals the landscape side inset.
	if (!(inset > 0) && allowUnrotatedFallback && insets.top >= 30.0) {
		inset = insets.top / width;
	}
	return (inset > 0 && inset < 0.25) ? inset : 0;
}

static double STS2TopInsetFromRect(CGRect bounds, UIEdgeInsets insets, CGRect guide, BOOL allowUnrotatedFallback, BOOL *isNotch) {
	CGFloat height = bounds.size.height;
	if (bounds.size.width < 200 || height < 200) {
		return 0;
	}
	double inset = insets.top / height;
	if (insets.top >= 30.0 && isNotch) {
		*isNotch = YES;
	}
	if (!CGRectIsEmpty(guide) && guide.size.width > 0 && guide.size.height > 0 &&
	    CGRectGetMinY(guide) >= CGRectGetMinY(bounds) - 0.5 &&
	    CGRectGetMaxY(guide) <= CGRectGetMaxY(bounds) + 0.5) {
		double guideTop = MAX(0.0, CGRectGetMinY(guide) - CGRectGetMinY(bounds));
		if (guideTop >= 30.0 && isNotch) {
			*isNotch = YES;
		}
		double guideInset = guideTop / height;
		if (guideInset > inset) {
			inset = guideInset;
		}
	}
	if (!(inset > 0) && allowUnrotatedFallback && insets.left > 0 && insets.right > 0) {
		double side = MAX(insets.left, insets.right);
		if (side >= 30.0) {
			inset = side / height;
			if (isNotch) {
				*isNotch = YES;
			}
		}
	}
	return (inset > 0 && inset < 0.25) ? inset : 0;
}

static double STS2WindowSideInset(UIWindow *window, BOOL *sawLandscape) {
	if (!window || window.hidden) {
		return 0;
	}
	BOOL allowFallback = STS2IsPhoneIdiom();
	double inset = 0;
	CGRect bounds = window.bounds;
	// During a fold, the scene, window and rendering view can each describe a different display.
	if (window.windowScene && !CGSizeEqualToSize(bounds.size, window.windowScene.coordinateSpace.bounds.size)) return 0;
	if (bounds.size.width > bounds.size.height && bounds.size.width >= 200 && bounds.size.height >= 200) {
		*sawLandscape = YES;
		inset = STS2SideInsetFromRect(bounds, window.safeAreaInsets, window.safeAreaLayoutGuide.layoutFrame, allowFallback);
	}
	UIView *view = window.rootViewController.viewIfLoaded;
	if (view) {
		CGRect viewBounds = view.bounds;
		if (CGSizeEqualToSize(viewBounds.size, bounds.size) && viewBounds.size.width > viewBounds.size.height &&
		    viewBounds.size.width >= 200 && viewBounds.size.height >= 200) {
			*sawLandscape = YES;
			double viewInset = STS2SideInsetFromRect(viewBounds, view.safeAreaInsets, view.safeAreaLayoutGuide.layoutFrame, allowFallback);
			if (viewInset > inset) {
				inset = viewInset;
			}
		}
	}
	if (!*sawLandscape && window.windowScene && UIInterfaceOrientationIsLandscape(window.windowScene.interfaceOrientation)) {
		*sawLandscape = YES;
	}
	return inset;
}

static double STS2WindowTopInset(UIWindow *window, BOOL *sawPortrait, BOOL *isNotch) {
	if (!window || window.hidden) {
		return 0;
	}
	BOOL allowFallback = STS2IsPhoneIdiom();
	double inset = 0;
	CGRect bounds = window.bounds;
	if (bounds.size.height > bounds.size.width && bounds.size.width >= 200 && bounds.size.height >= 200) {
		*sawPortrait = YES;
		inset = STS2TopInsetFromRect(bounds, window.safeAreaInsets, window.safeAreaLayoutGuide.layoutFrame, allowFallback, isNotch);
	}
	UIView *view = window.rootViewController.viewIfLoaded;
	if (view) {
		CGRect viewBounds = view.bounds;
		if (viewBounds.size.height > viewBounds.size.width && viewBounds.size.width >= 200 && viewBounds.size.height >= 200) {
			*sawPortrait = YES;
			double viewInset = STS2TopInsetFromRect(viewBounds, view.safeAreaInsets, view.safeAreaLayoutGuide.layoutFrame, allowFallback, isNotch);
			if (viewInset > inset) {
				inset = viewInset;
			}
		}
	}
	if (!*sawPortrait && window.windowScene && UIInterfaceOrientationIsPortrait(window.windowScene.interfaceOrientation)) {
		*sawPortrait = YES;
	}
	return inset;
}

extern "C" __attribute__((visibility("default"))) double sts2_screen_side_inset(void) {
	double fallback = 0;
	BOOL sawLandscape = NO;
	UIWindow *delegateWindow = STS2DelegateWindow();
	STS2CheckDisplaySize(delegateWindow);
	if (STS2IsWindowFittedForSafeEdges(delegateWindow)) {
		gLastLandscapeSideInset = 0;
		return 0;
	}
	if (delegateWindow.bounds.size.width > delegateWindow.bounds.size.height && STS2HasClearEdges(delegateWindow)) {
		gLastLandscapeSideInset = 0;
		return 0;
	}
	// A cutout on just one edge stays on a side in portrait. It cannot stand in for a top notch.
	if (delegateWindow.safeAreaInsets.left != delegateWindow.safeAreaInsets.right) {
		gLastLandscapeSideInset = 0;
		return STS2WindowSideInset(delegateWindow, &sawLandscape);
	}
	BOOL sawDelegate = NO;
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (window == delegateWindow) {
				sawDelegate = YES;
			}
			double inset = STS2WindowSideInset(window, &sawLandscape);
			if (window.isKeyWindow && inset > 0) {
				gLastLandscapeSideInset = inset;
				return inset;
			}
			if (inset > fallback) {
				fallback = inset;
			}
		}
	}
	if (delegateWindow && !sawDelegate) {
		double inset = STS2WindowSideInset(delegateWindow, &sawLandscape);
		if (inset > fallback) {
			fallback = inset;
		}
	}
	if (fallback > 0) {
		gLastLandscapeSideInset = fallback;
		return fallback;
	}
	if (sawLandscape) {
		if (gLastLandscapeSideInset > 0) {
			return gLastLandscapeSideInset;
		}
		if (STS2IsPhoneIdiom() && gLastPortraitNotchInset > 0) {
			return gLastPortraitNotchInset;
		}
	}
	return 0;
}

// The game's top safe-area inset in portrait (STS2Mobile.Platform/SafeAreaCanvas.cs), as a fraction of the window's height,
// so the portrait top bar sits below the notch or Dynamic Island. Inspects window and root view controller view across
// connected scenes and the delegate window, and remembers the last positive portrait inset across brief transitions.
extern "C" __attribute__((visibility("default"))) double sts2_screen_top_inset(void) {
	double fallback = 0;
	BOOL sawPortrait = NO;
	BOOL isNotch = NO;
	UIWindow *delegateWindow = STS2DelegateWindow();
	STS2CheckDisplaySize(delegateWindow);
	if (delegateWindow.bounds.size.height > delegateWindow.bounds.size.width && STS2HasClearEdges(delegateWindow)) {
		gLastPortraitTopInset = gLastPortraitNotchInset = 0;
		return 0;
	}
	if (delegateWindow.bounds.size.height > delegateWindow.bounds.size.width &&
	    (delegateWindow.safeAreaInsets.left != delegateWindow.safeAreaInsets.right ||
	     delegateWindow.bounds.size.width < delegateWindow.windowScene.coordinateSpace.bounds.size.width - 0.5)) {
		return delegateWindow.safeAreaInsets.top / delegateWindow.bounds.size.height;
	}
	BOOL sawDelegate = NO;
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (window == delegateWindow) {
				sawDelegate = YES;
			}
			double inset = STS2WindowTopInset(window, &sawPortrait, &isNotch);
			if (window.isKeyWindow && inset > 0) {
				gLastPortraitTopInset = inset;
				if (isNotch) {
					gLastPortraitNotchInset = inset;
				}
				return inset;
			}
			if (inset > fallback) {
				fallback = inset;
			}
		}
	}
	if (delegateWindow && !sawDelegate) {
		double inset = STS2WindowTopInset(delegateWindow, &sawPortrait, &isNotch);
		if (inset > fallback) {
			fallback = inset;
		}
	}
	if (fallback > 0) {
		gLastPortraitTopInset = fallback;
		if (isNotch) {
			gLastPortraitNotchInset = fallback;
		}
		return fallback;
	}
	if (sawPortrait) {
		if (gLastPortraitTopInset > 0) {
			return gLastPortraitTopInset;
		}
		if (STS2IsPhoneIdiom() && gLastLandscapeSideInset > 0) {
			return gLastLandscapeSideInset;
		}
	}
	return 0;
}

// Compact summary of the active window, root view, scene and screen safe-area geometry for diagnostics.
// Called on the main thread; the text lasts until the next call.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
extern "C" __attribute__((visibility("default"))) const char *sts2_safe_area_state(void) {
	static char text[512];
	int sceneCount = 0;
	UIWindowScene *pickedScene = nil;
	UIWindow *pickedWindow = nil;
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		sceneCount++;
		UIWindowScene *windowScene = (UIWindowScene *)scene;
		if (!pickedScene) {
			pickedScene = windowScene;
		}
		for (UIWindow *window in windowScene.windows) {
			if (window.isKeyWindow) {
				pickedScene = windowScene;
				pickedWindow = window;
			} else if (!pickedWindow && !window.hidden) {
				pickedScene = windowScene;
				pickedWindow = window;
			}
		}
	}
	UIWindow *delegateWindow = STS2DelegateWindow();
	if (!pickedWindow) {
		pickedWindow = delegateWindow;
	}
	CGRect sceneBounds = pickedScene ? pickedScene.coordinateSpace.bounds : CGRectZero;
	CGRect effBounds = CGRectZero;
	if (@available(iOS 26.0, *)) {
		if (pickedScene) {
			effBounds = pickedScene.effectiveGeometry.coordinateSpace.bounds;
		}
	}
	long orient = pickedScene ? (long)pickedScene.interfaceOrientation : 0;
	CGRect statusFrame = pickedScene && pickedScene.statusBarManager ? pickedScene.statusBarManager.statusBarFrame : CGRectZero;
	UIScreen *screen = pickedScene ? pickedScene.screen : UIScreen.mainScreen;
	CGRect screenBounds = screen ? screen.bounds : CGRectZero;
	CGRect nativeBounds = screen ? screen.nativeBounds : CGRectZero;
	double scale = screen ? (double)screen.scale : 0;
	double nativeScale = screen ? (double)screen.nativeScale : 0;
	if (!pickedWindow) {
		snprintf(text, sizeof text, "scenes=%d no-window screen=%.0fx%.0f scale=%.2f/%.2f native=%.0fx%.0f",
		         sceneCount, screenBounds.size.width, screenBounds.size.height, scale, nativeScale,
		         nativeBounds.size.width, nativeBounds.size.height);
		return text;
	}
	CGRect winBounds = pickedWindow.bounds;
	UIEdgeInsets winSafe = pickedWindow.safeAreaInsets;
	CGRect winGuide = pickedWindow.safeAreaLayoutGuide.layoutFrame;
	UIView *view = pickedWindow.rootViewController.viewIfLoaded;
	CGRect viewBounds = view ? view.bounds : CGRectZero;
	UIEdgeInsets viewSafe = view ? view.safeAreaInsets : UIEdgeInsetsZero;
	CGRect viewGuide = view ? view.safeAreaLayoutGuide.layoutFrame : CGRectZero;
	int delSame = (delegateWindow == pickedWindow) ? 1 : 0;
	int written = snprintf(
	    text, sizeof text,
	    "scenes=%d orient=%ld scene=%.0fx%.0f eff=%.0fx%.0f win=%.0fx%.0f key=%d hid=%d "
	    "winSafe=(%.1f,%.1f,%.1f,%.1f) winGuide=(%.0f,%.0f,%.0f,%.0f) "
	    "view=%.0fx%.0f viewSafe=(%.1f,%.1f,%.1f,%.1f) viewGuide=(%.0f,%.0f,%.0f,%.0f) "
	    "screen=%.0fx%.0f scale=%.2f/%.2f native=%.0fx%.0f status=%.0fx%.0f delSame=%d",
	    sceneCount, orient, sceneBounds.size.width, sceneBounds.size.height, effBounds.size.width, effBounds.size.height,
	    winBounds.size.width, winBounds.size.height, (int)pickedWindow.isKeyWindow, (int)pickedWindow.hidden,
	    winSafe.top, winSafe.left, winSafe.bottom, winSafe.right,
	    winGuide.origin.x, winGuide.origin.y, winGuide.size.width, winGuide.size.height,
	    viewBounds.size.width, viewBounds.size.height,
	    viewSafe.top, viewSafe.left, viewSafe.bottom, viewSafe.right,
	    viewGuide.origin.x, viewGuide.origin.y, viewGuide.size.width, viewGuide.size.height,
	    screenBounds.size.width, screenBounds.size.height, scale, nativeScale,
	    nativeBounds.size.width, nativeBounds.size.height,
	    statusFrame.size.width, statusFrame.size.height, delSame);
	if (!delSame && delegateWindow && written > 0 && (size_t)written < sizeof text) {
		CGRect db = delegateWindow.bounds;
		UIEdgeInsets ds = delegateWindow.safeAreaInsets;
		snprintf(text + written, sizeof text - (size_t)written,
		         " delWin=%.0fx%.0f delSafe=(%.1f,%.1f,%.1f,%.1f)",
		         db.size.width, db.size.height, ds.top, ds.left, ds.bottom, ds.right);
	}
	return text;
}
#pragma clang diagnostic pop

#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
// A window fitted beside the camera can be narrower than its scene in portrait.
extern "C" __attribute__((visibility("default"))) double sts2_screen_short_edge_points(void) {
	UIWindow *window = STS2DelegateWindow();
	UIWindowScene *scene = window.windowScene;
	if (!scene) {
		for (UIScene *connected in UIApplication.sharedApplication.connectedScenes) {
			if ([connected isKindOfClass:UIWindowScene.class]) {
				scene = (UIWindowScene *)connected;
				break;
			}
		}
	}
	CGSize size = STS2IsWindowFittedForSafeEdges(window) ? window.bounds.size :
		(scene ? scene.coordinateSpace.bounds.size : UIScreen.mainScreen.bounds.size);
	if (size.width < 200 || size.height < 200) return 0;
	return (double)MIN(size.width, size.height);
}
#pragma clang diagnostic pop

// Holding the functions here keeps the linker from removing them: nothing in the app calls them directly, the managed side finds them by name.
__attribute__((used)) static void *volatile gOrientationExports[] = {
	(void *)&sts2_orientation_set, (void *)&sts2_screen_fit_set, (void *)&sts2_defer_edges_set,
	(void *)&sts2_screen_side_inset, (void *)&sts2_screen_top_inset, (void *)&sts2_screen_short_edge_points,
	(void *)&sts2_gestures_state, (void *)&sts2_safe_area_state};

@interface STS2OrientationGuard : NSObject
@end

@implementation STS2OrientationGuard

// Runs when the app image is loaded, before UIKit creates the engine's delegate and asks it anything.
+ (void)load {
	Class delegate = NSClassFromString(kEngineDelegateClass);
	if (delegate) {
		// Type encoding of -application:supportedInterfaceOrientationsForWindow: (returns NSUInteger).
		class_addMethod(delegate, @selector(application:supportedInterfaceOrientationsForWindow:), (IMP)STS2SupportedOrientations, "Q@:@@");
	}
	Class controller = NSClassFromString(kEngineViewControllerClass);
	if (controller) {
		// Replaces the engine's own answers (or adds them if it has none). Both return NSUInteger / BOOL.
		class_replaceMethod(controller, @selector(preferredScreenEdgesDeferringSystemGestures), (IMP)STS2DeferredEdges, "Q@:");
		class_replaceMethod(controller, @selector(prefersHomeIndicatorAutoHidden), (IMP)STS2HidesHomeIndicator, "B@:");
	}
	NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
	for (NSNotificationName name in @[ UIApplicationDidFinishLaunchingNotification, UIApplicationDidBecomeActiveNotification,
				 UIApplicationWillResignActiveNotification, UIDeviceOrientationDidChangeNotification ]) {
		[center addObserverForName:name
							object:nil
							 queue:NSOperationQueue.mainQueue
						usingBlock:^(NSNotification *notification) {
							STS2KeepOrientation();
							STS2RefreshSystemGestures();
						}];
	}
	// A scene can also be resized with no notification the app sees, so look once a second as well.
	[center addObserverForName:UIApplicationDidFinishLaunchingNotification
						object:nil
						 queue:NSOperationQueue.mainQueue
					usingBlock:^(NSNotification *notification) {
						[NSTimer scheduledTimerWithTimeInterval:1.0
														repeats:YES
														  block:^(NSTimer *timer) {
															  STS2KeepOrientation();
															  STS2FitWindowForSafeEdges(STS2DelegateWindow());
														  }];
					}];
}

@end
