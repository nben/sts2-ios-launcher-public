// Godot 4.5.1 creates the controller before UIKit connects the scene. Its services
// rely on app delegate callbacks for focus, pause and audio even with a scene delegate.
#import <UIKit/UIKit.h>

// Godot's iOS display server sizes its viewport with UIScreen.mainScreen.scale,
// while touch events use the rendering view's contentScaleFactor. The view and
// its layer initially cache that scale, so refresh both after a scene change.
@protocol STS2RenderingView
@property(nonatomic, readonly) CALayer *renderingLayer;
@end

static void STS2SyncRenderScale(UIWindow *window) {
	UIView *view = window.rootViewController.viewIfLoaded;
	if (![view respondsToSelector:@selector(renderingLayer)]) {
		return;
	}
	CALayer *layer = [(id<STS2RenderingView>)view renderingLayer];
	CGFloat scale = UIScreen.mainScreen.scale;
	if (view.contentScaleFactor != scale || (layer && layer.contentsScale != scale)) {
		view.contentScaleFactor = scale;
		layer.contentsScale = scale;
		[view setNeedsLayout];
	}
}

extern "C" void STS2FitWindowForSafeEdges(UIWindow *window);

// Calls an optional UIApplicationDelegate method that takes the application, if the delegate has it.
static void STS2ForwardToAppDelegate(SEL selector) {
	UIApplication *application = UIApplication.sharedApplication;
	id<UIApplicationDelegate> delegate = application.delegate;
	if ([delegate respondsToSelector:selector]) {
		((void (*)(id, SEL, UIApplication *))[(id)delegate methodForSelector:selector])(delegate, selector, application);
	}
}

// native/mod_import.mm: queues a .zip from Open In or the Share Sheet for the mod importer.
extern "C" void sts2_mod_import_receive(NSURL *url);

@protocol STS2AppDelegateServices <NSObject>
@property(class, readonly) NSArray<id<UIApplicationDelegate>> *services;
@end

// UIKit can crop a landscape window on the inner display when the window predates its scene.
// Godot exposes the window through the service that created its view controller.
static UIWindow *STS2ConnectWindow(UIWindowScene *scene, id<UIApplicationDelegate> delegate, UIWindow *window) {
	Class<STS2AppDelegateServices> engine = (Class<STS2AppDelegateServices>)delegate.class;
	if (!window.windowScene && [engine respondsToSelector:@selector(services)]) {
		for (id<UIApplicationDelegate> service in [engine services]) {
			if (![service respondsToSelector:@selector(window)] || ![service respondsToSelector:@selector(setWindow:)] ||
			    service.window != window) continue;
			UIViewController *controller = window.rootViewController;
			window.hidden = YES;
			window.rootViewController = nil;
			service.window = [[UIWindow alloc] initWithWindowScene:scene];
			service.window.rootViewController = controller;
			return service.window;
		}
	}
	window.windowScene = scene;
	return window;
}

@interface STS2SceneDelegate : UIResponder <UIWindowSceneDelegate>
@property(strong, nonatomic) UIWindow *window;
@end

@implementation STS2SceneDelegate

- (void)scene:(UIScene *)scene willConnectToSession:(UISceneSession *)session options:(UISceneConnectionOptions *)connectionOptions {
	if (![scene isKindOfClass:UIWindowScene.class]) {
		return;
	}
	UIWindowScene *windowScene = (UIWindowScene *)scene;
	id<UIApplicationDelegate> delegate = UIApplication.sharedApplication.delegate;
	UIWindow *window = [delegate respondsToSelector:@selector(window)] ? delegate.window : nil;
	if (!window) {
		// The engine makes its window before any scene connects; without it there is nothing to show.
		return;
	}
	window = STS2ConnectWindow(windowScene, delegate, window);
	window.frame = windowScene.coordinateSpace.bounds;
	[window makeKeyAndVisible];
	self.window = window;
	STS2SyncRenderScale(window);
	// A .zip opened in the app while it was not running.
	for (UIOpenURLContext *context in connectionOptions.URLContexts) {
		sts2_mod_import_receive(context.URL);
	}
}

- (void)scene:(UIScene *)scene openURLContexts:(NSSet<UIOpenURLContext *> *)URLContexts {
	for (UIOpenURLContext *context in URLContexts) {
		sts2_mod_import_receive(context.URL);
	}
}

- (void)windowScene:(UIWindowScene *)windowScene didUpdateEffectiveGeometry:(UIWindowSceneGeometry *)previousGeometry API_AVAILABLE(ios(26.0)) {
	UIWindow *window = self.window;
	if (!window || window.windowScene != windowScene) {
		return;
	}
	CGRect bounds = windowScene.effectiveGeometry.coordinateSpace.bounds;
	if (!CGRectIsEmpty(bounds) && !CGRectEqualToRect(window.frame, bounds)) {
		// Godot resizes its rendering layer and viewport when its view lays out at the new size.
		window.frame = bounds;
	}
	STS2FitWindowForSafeEdges(window);
	STS2SyncRenderScale(window);
	// The outer display's camera inset can arrive after the new geometry.
	dispatch_async(dispatch_get_main_queue(), ^{
		STS2FitWindowForSafeEdges(window);
	});
}

- (void)sceneDidBecomeActive:(UIScene *)scene {
	STS2FitWindowForSafeEdges(self.window);
	STS2SyncRenderScale(self.window);
	STS2ForwardToAppDelegate(@selector(applicationDidBecomeActive:));
}

- (void)sceneWillResignActive:(UIScene *)scene {
	STS2ForwardToAppDelegate(@selector(applicationWillResignActive:));
}

- (void)sceneDidEnterBackground:(UIScene *)scene {
	STS2ForwardToAppDelegate(@selector(applicationDidEnterBackground:));
}

- (void)sceneWillEnterForeground:(UIScene *)scene {
	STS2ForwardToAppDelegate(@selector(applicationWillEnterForeground:));
}

@end
