// A plain UIKit screen over the engine, for the end of setup.
//
// The shader warmup makes the phone's GPU report faults (gpuEvent reports: "MMU interrupt", with a compute slot active), after
// which nothing the engine submits reaches the screen until the app is started again, though its main loop and the warmup carry on.
// UIKit draws through the system, not through the engine's queue, so progress drawn here keeps moving and the button keeps working
// whatever state the GPU is in. The screen stays until the app closes: the next launch starts the engine clean.
//
// The managed host (STS2Mobile.Platform/SetupOverlay.cs) looks the sts2_overlay_* functions up in the app by name, on the main thread.
#include <stdio.h>
#include <unistd.h>
#import <UIKit/UIKit.h>

// Layout units matching the launcher's 1080-wide portrait canvas.
static const CGFloat STS2CanvasWidth = 1080.0;
static const CGFloat STS2ContentWidth = 1040.0;
static const CGFloat STS2HeadingSize = 84.0, STS2BodySize = 40.0, STS2StepSize = 40.0, STS2ButtonHeight = 140.0,
					 STS2Gap = 28.0, STS2Side = 48.0, STS2StepHeight = 76.0;

extern "C" int sts2_appearance_override(void);

static UIUserInterfaceStyle STS2OverlayStyleForMode(int mode) {
	if (mode == 1) {
		return UIUserInterfaceStyleLight;
	}
	if (mode == 2) {
		return UIUserInterfaceStyleDark;
	}
	return UIUserInterfaceStyleUnspecified;
}

static UIFont *STS2HeadingFont(CGFloat size) {
	return [UIFont systemFontOfSize:size weight:UIFontWeightBold];
}

// Vertical rail segment matching ClimbRail: solid green after completed steps, dashed separator for upcoming steps.
@interface STS2RailSegmentView : UIView
@property(nonatomic) BOOL dashed;
@property(nonatomic) CGFloat unit;
@property(strong, nonatomic) UIColor *lineColor;
@end

@implementation STS2RailSegmentView

+ (Class)layerClass {
	return [CAShapeLayer class];
}

- (void)applyStrokeColor {
	CAShapeLayer *shape = (CAShapeLayer *)self.layer;
	shape.strokeColor = [self.lineColor resolvedColorWithTraitCollection:self.traitCollection].CGColor;
}

- (void)layoutSubviews {
	[super layoutSubviews];
	CAShapeLayer *shape = (CAShapeLayer *)self.layer;
	CGFloat midX = CGRectGetMidX(self.bounds);
	UIBezierPath *path = [UIBezierPath bezierPath];
	[path moveToPoint:CGPointMake(midX, 0)];
	[path addLineToPoint:CGPointMake(midX, CGRectGetHeight(self.bounds))];
	shape.path = path.CGPath;
	[self applyStrokeColor];
	shape.fillColor = UIColor.clearColor.CGColor;
	shape.lineWidth = (self.dashed ? 3.0 : 4.0) * self.unit;
	shape.lineDashPattern = self.dashed ? @[ @(10.0 * self.unit), @(10.0 * self.unit) ] : nil;
}

- (void)traitCollectionDidChange:(UITraitCollection *)previousTraitCollection {
	[super traitCollectionDidChange:previousTraitCollection];
	[self applyStrokeColor];
}

@end

// Step node circle whose CALayer border colour is resolved again when Light or Dark changes.
@interface STS2StepDotView : UIView
@property(strong, nonatomic) UIColor *ringColor;
@end

@implementation STS2StepDotView

- (void)applyRingColor {
	self.layer.borderColor = self.ringColor
		? [self.ringColor resolvedColorWithTraitCollection:self.traitCollection].CGColor
		: NULL;
}

- (void)layoutSubviews {
	[super layoutSubviews];
	[self applyRingColor];
}

- (void)traitCollectionDidChange:(UITraitCollection *)previousTraitCollection {
	[super traitCollectionDidChange:previousTraitCollection];
	[self applyRingColor];
}

@end

// White checkmark drawn inside a completed step node, as in ClimbRail.cs.
@interface STS2CheckmarkView : UIView
@property(nonatomic) CGFloat unit;
@end

@implementation STS2CheckmarkView

+ (Class)layerClass {
	return [CAShapeLayer class];
}

- (void)layoutSubviews {
	[super layoutSubviews];
	CAShapeLayer *shape = (CAShapeLayer *)self.layer;
	CGFloat cx = CGRectGetMidX(self.bounds);
	CGFloat cy = CGRectGetMidY(self.bounds);
	CGFloat u = self.unit;
	UIBezierPath *path = [UIBezierPath bezierPath];
	[path moveToPoint:CGPointMake(cx - 7.0 * u, cy)];
	[path addLineToPoint:CGPointMake(cx - 2.0 * u, cy + 6.0 * u)];
	[path addLineToPoint:CGPointMake(cx + 8.0 * u, cy - 6.0 * u)];
	shape.path = path.CGPath;
	shape.strokeColor = UIColor.whiteColor.CGColor;
	shape.fillColor = UIColor.clearColor.CGColor;
	shape.lineWidth = 3.5 * u;
	shape.lineCap = kCALineCapRound;
	shape.lineJoin = kCALineJoinRound;
}

@end

// Primary action button using UIKit's dynamic systemBlueColor in both Light and Dark Mode.
@interface STS2PrimaryButton : UIButton
@end

@implementation STS2PrimaryButton

- (void)setHighlighted:(BOOL)highlighted {
	[super setHighlighted:highlighted];
	self.backgroundColor = highlighted ? [UIColor.systemBlueColor colorWithAlphaComponent:0.82] : UIColor.systemBlueColor;
}

@end

@interface STS2SetupOverlay : UIView
@property(strong, nonatomic) UIScrollView *scroll;
@property(strong, nonatomic) UIStackView *steps;
@property(strong, nonatomic) UILabel *title;
@property(strong, nonatomic) UILabel *status;
@property(strong, nonatomic) UIProgressView *bar;
@property(strong, nonatomic) UIView *dock;
@property(strong, nonatomic) UIButton *button;
@property(nonatomic) CGFloat unit;
@property(copy, nonatomic) NSString *shownSteps;
@property(strong, nonatomic) NSMutableArray<UIView *> *railSegments;
@end

static STS2SetupOverlay *gOverlay = nil;

static UIWindow *STS2KeyWindow(void) {
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class]) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (window.isKeyWindow) {
				return window;
			}
		}
	}
	return nil;
}

@implementation STS2SetupOverlay

- (instancetype)initWithFrame:(CGRect)frame {
	self = [super initWithFrame:frame];
	if (!self) {
		return nil;
	}
	self.overrideUserInterfaceStyle = STS2OverlayStyleForMode(sts2_appearance_override());
	self.backgroundColor = UIColor.systemGroupedBackgroundColor;
	self.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
	// The narrow side, so a landscape screen (a failure after the game turned) keeps the same sizes.
	CGFloat unit = MIN(frame.size.width, frame.size.height) / STS2CanvasWidth;
	_unit = unit;
	_railSegments = [NSMutableArray array];

	UILabel *wordmark = [[UILabel alloc] init];
	wordmark.text = @"STS2 Mobile";
	wordmark.font = [UIFont systemFontOfSize:46.0 * unit weight:UIFontWeightSemibold];
	wordmark.textColor = UIColor.labelColor;
	wordmark.textAlignment = NSTextAlignmentCenter;

	_title = [[UILabel alloc] init];
	_title.font = STS2HeadingFont(STS2HeadingSize * unit);
	_title.textColor = UIColor.labelColor;
	_title.numberOfLines = 0;

	// The steps card, drawn like the cards of LauncherControls.Section.
	UIView *stepsCard = [[UIView alloc] init];
	stepsCard.backgroundColor = UIColor.secondarySystemGroupedBackgroundColor;
	stepsCard.layer.cornerRadius = 32.0 * unit;
	_steps = [[UIStackView alloc] init];
	_steps.axis = UILayoutConstraintAxisVertical;
	_steps.translatesAutoresizingMaskIntoConstraints = NO;
	[stepsCard addSubview:_steps];
	[NSLayoutConstraint activateConstraints:@[
		[_steps.topAnchor constraintEqualToAnchor:stepsCard.topAnchor constant:26.0 * unit],
		[_steps.bottomAnchor constraintEqualToAnchor:stepsCard.bottomAnchor constant:-26.0 * unit],
		[_steps.leadingAnchor constraintEqualToAnchor:stepsCard.leadingAnchor constant:36.0 * unit],
		[_steps.trailingAnchor constraintEqualToAnchor:stepsCard.trailingAnchor constant:-36.0 * unit],
	]];

	_status = [[UILabel alloc] init];
	_status.font = [UIFont systemFontOfSize:STS2BodySize * unit];
	_status.textColor = UIColor.secondaryLabelColor;
	_status.numberOfLines = 0;

	_bar = [[UIProgressView alloc] initWithProgressViewStyle:UIProgressViewStyleDefault];
	_bar.progressTintColor = UIColor.systemBlueColor;
	_bar.trackTintColor = UIColor.systemFillColor;
	_bar.layer.cornerRadius = 9.0 * unit;
	_bar.clipsToBounds = YES;

	// Scrollable body pinned above the bottom button dock so 7-step ShowReopen never overlaps in landscape.
	_scroll = [[UIScrollView alloc] init];
	_scroll.alwaysBounceVertical = NO;
	_scroll.showsVerticalScrollIndicator = YES;
	_scroll.indicatorStyle = UIScrollViewIndicatorStyleDefault;
	_scroll.translatesAutoresizingMaskIntoConstraints = NO;

	UIStackView *column = [[UIStackView alloc] initWithArrangedSubviews:@[ wordmark, _title, stepsCard, _status, _bar ]];
	column.axis = UILayoutConstraintAxisVertical;
	column.spacing = STS2Gap * unit;
	column.translatesAutoresizingMaskIntoConstraints = NO;
	[_scroll addSubview:column];

	_dock = [[UIView alloc] init];
	_dock.backgroundColor = UIColor.systemGroupedBackgroundColor;
	_dock.translatesAutoresizingMaskIntoConstraints = NO;

	UIView *dockDivider = [[UIView alloc] init];
	dockDivider.backgroundColor = UIColor.separatorColor;
	dockDivider.translatesAutoresizingMaskIntoConstraints = NO;
	[_dock addSubview:dockDivider];

	_button = [STS2PrimaryButton buttonWithType:UIButtonTypeCustom];
	_button.backgroundColor = UIColor.systemBlueColor;
	_button.layer.cornerRadius = 30.0 * unit;
	_button.titleLabel.font = [UIFont systemFontOfSize:46.0 * unit weight:UIFontWeightSemibold];
	[_button setTitleColor:UIColor.whiteColor forState:UIControlStateNormal];
	[_button setTitleColor:UIColor.whiteColor forState:UIControlStateHighlighted];
	[_button addTarget:self action:@selector(close) forControlEvents:UIControlEventTouchUpInside];
	_button.translatesAutoresizingMaskIntoConstraints = NO;
	[_dock addSubview:_button];

	UIStackView *shell = [[UIStackView alloc] initWithArrangedSubviews:@[ _scroll, _dock ]];
	shell.axis = UILayoutConstraintAxisVertical;
	shell.spacing = 0;
	shell.translatesAutoresizingMaskIntoConstraints = NO;
	[self addSubview:shell];

	UILayoutGuide *safe = self.safeAreaLayoutGuide;
	UILayoutGuide *content = _scroll.contentLayoutGuide;
	UILayoutGuide *frameGuide = _scroll.frameLayoutGuide;

	NSLayoutConstraint *columnFillWidth = [column.widthAnchor constraintEqualToAnchor:frameGuide.widthAnchor constant:-2.0 * STS2Side * unit];
	columnFillWidth.priority = UILayoutPriorityDefaultHigh;
	NSLayoutConstraint *buttonFillWidth = [_button.widthAnchor constraintEqualToAnchor:_dock.widthAnchor constant:-2.0 * STS2Side * unit];
	buttonFillWidth.priority = UILayoutPriorityDefaultHigh;

	[NSLayoutConstraint activateConstraints:@[
		[shell.topAnchor constraintEqualToAnchor:safe.topAnchor],
		[shell.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor],
		[shell.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor],
		[shell.bottomAnchor constraintEqualToAnchor:safe.bottomAnchor],

		[content.widthAnchor constraintEqualToAnchor:frameGuide.widthAnchor],
		[column.topAnchor constraintEqualToAnchor:content.topAnchor constant:24.0 * unit],
		[column.bottomAnchor constraintEqualToAnchor:content.bottomAnchor constant:-28.0 * unit],
		[column.centerXAnchor constraintEqualToAnchor:content.centerXAnchor],
		columnFillWidth,
		[column.widthAnchor constraintLessThanOrEqualToConstant:STS2ContentWidth * unit],
		[_bar.heightAnchor constraintEqualToConstant:18.0 * unit],

		[dockDivider.topAnchor constraintEqualToAnchor:_dock.topAnchor],
		[dockDivider.leadingAnchor constraintEqualToAnchor:_dock.leadingAnchor],
		[dockDivider.trailingAnchor constraintEqualToAnchor:_dock.trailingAnchor],
		[dockDivider.heightAnchor constraintEqualToConstant:MAX(1.0, 2.0 * unit)],

		[_button.topAnchor constraintEqualToAnchor:dockDivider.bottomAnchor constant:22.0 * unit],
		[_button.bottomAnchor constraintEqualToAnchor:_dock.bottomAnchor constant:-24.0 * unit],
		[_button.centerXAnchor constraintEqualToAnchor:_dock.centerXAnchor],
		buttonFillWidth,
		[_button.widthAnchor constraintLessThanOrEqualToConstant:STS2ContentWidth * unit],
		[_button.heightAnchor constraintEqualToConstant:STS2ButtonHeight * unit],
	]];
	return self;
}

// One row of the climb: a node and the step's name. The state is 0 done, 1 current, 2 waiting.
- (UIView *)stepRow:(NSString *)label state:(NSInteger)state dotOut:(UIView *__strong *)dotOut {
	CGFloat unit = _unit;
	CGFloat slot = 44.0 * unit;
	CGFloat node = (state == 1 ? 36.0 : 32.0) * unit;

	UIView *dotSlot = [[UIView alloc] init];
	dotSlot.translatesAutoresizingMaskIntoConstraints = NO;

	STS2StepDotView *dot = [[STS2StepDotView alloc] init];
	dot.layer.cornerRadius = node / 2.0;
	dot.layer.borderWidth = (state == 0 ? 0.0 : (state == 1 ? 5.0 : 3.0)) * unit;
	dot.ringColor = state == 0 ? nil : (state == 1 ? UIColor.systemBlueColor : UIColor.separatorColor);
	dot.backgroundColor = state == 0 ? UIColor.systemGreenColor : UIColor.secondarySystemGroupedBackgroundColor;
	dot.translatesAutoresizingMaskIntoConstraints = NO;
	[dotSlot addSubview:dot];

	[NSLayoutConstraint activateConstraints:@[
		[dotSlot.widthAnchor constraintEqualToConstant:slot],
		[dotSlot.heightAnchor constraintEqualToConstant:slot],
		[dot.widthAnchor constraintEqualToConstant:node],
		[dot.heightAnchor constraintEqualToConstant:node],
		[dot.centerXAnchor constraintEqualToAnchor:dotSlot.centerXAnchor],
		[dot.centerYAnchor constraintEqualToAnchor:dotSlot.centerYAnchor],
	]];

	if (state == 0) {
		STS2CheckmarkView *check = [[STS2CheckmarkView alloc] init];
		check.unit = unit;
		check.backgroundColor = UIColor.clearColor;
		check.translatesAutoresizingMaskIntoConstraints = NO;
		[dot addSubview:check];
		[NSLayoutConstraint activateConstraints:@[
			[check.topAnchor constraintEqualToAnchor:dot.topAnchor],
			[check.bottomAnchor constraintEqualToAnchor:dot.bottomAnchor],
			[check.leadingAnchor constraintEqualToAnchor:dot.leadingAnchor],
			[check.trailingAnchor constraintEqualToAnchor:dot.trailingAnchor],
		]];
	} else if (state == 1) {
		CGFloat inner = 18.0 * unit;
		UIView *core = [[UIView alloc] init];
		core.backgroundColor = UIColor.systemBlueColor;
		core.layer.cornerRadius = inner / 2.0;
		core.translatesAutoresizingMaskIntoConstraints = NO;
		[dot addSubview:core];
		[NSLayoutConstraint activateConstraints:@[
			[core.widthAnchor constraintEqualToConstant:inner],
			[core.heightAnchor constraintEqualToConstant:inner],
			[core.centerXAnchor constraintEqualToAnchor:dot.centerXAnchor],
			[core.centerYAnchor constraintEqualToAnchor:dot.centerYAnchor],
		]];
	}

	if (dotOut) {
		*dotOut = dotSlot;
	}

	UILabel *name = [[UILabel alloc] init];
	name.text = label;
	name.font = [UIFont systemFontOfSize:STS2StepSize * unit weight:(state == 1 ? UIFontWeightSemibold : UIFontWeightRegular)];
	name.textColor = state == 1 ? UIColor.labelColor : (state == 0 ? UIColor.secondaryLabelColor : UIColor.tertiaryLabelColor);

	UIStackView *row = [[UIStackView alloc] initWithArrangedSubviews:@[ dotSlot, name ]];
	row.axis = UILayoutConstraintAxisHorizontal;
	row.alignment = UIStackViewAlignmentCenter;
	row.spacing = 32.0 * unit;
	[NSLayoutConstraint activateConstraints:@[
		[row.heightAnchor constraintEqualToConstant:STS2StepHeight * unit],
	]];
	return row;
}

// The steps as the launcher draws them: "label=state" joined by tabs, first step at the bottom, so the list climbs.
- (void)setStepLine:(NSString *)steps {
	// Progress comes many times a second during the warmup, with the same steps.
	if ([steps isEqualToString:_shownSteps]) {
		return;
	}
	_shownSteps = [steps copy];
	for (UIView *seg in _railSegments) {
		[seg removeFromSuperview];
	}
	[_railSegments removeAllObjects];
	for (UIView *view in _steps.arrangedSubviews) {
		[_steps removeArrangedSubview:view];
		[view removeFromSuperview];
	}

	NSMutableArray<UIView *> *dots = [NSMutableArray array];
	NSMutableArray<NSNumber *> *states = [NSMutableArray array];
	for (NSString *entry in [[steps componentsSeparatedByString:@"\t"] reverseObjectEnumerator]) {
		NSArray<NSString *> *parts = [entry componentsSeparatedByString:@"="];
		if (parts.count == 2) {
			NSInteger state = MIN(parts[1].integerValue, 2);
			UIView *dotSlot = nil;
			[_steps addArrangedSubview:[self stepRow:parts[0] state:state dotOut:&dotSlot]];
			[dots addObject:dotSlot];
			[states addObject:@(state)];
		}
	}
	_steps.superview.hidden = _steps.arrangedSubviews.count == 0;

	// Draw one rail segment per step pair behind the nodes: green solid above a completed step, dashed separator otherwise.
	for (NSUInteger i = 0; i + 1 < dots.count; i++) {
		BOOL lowerDone = states[i + 1].integerValue == 0;
		STS2RailSegmentView *segment = [[STS2RailSegmentView alloc] init];
		segment.dashed = !lowerDone;
		segment.unit = _unit;
		segment.lineColor = lowerDone ? UIColor.systemGreenColor : UIColor.separatorColor;
		segment.backgroundColor = UIColor.clearColor;
		segment.translatesAutoresizingMaskIntoConstraints = NO;
		[_steps insertSubview:segment atIndex:0];
		[_railSegments addObject:segment];
		[NSLayoutConstraint activateConstraints:@[
			[segment.centerXAnchor constraintEqualToAnchor:dots[i].centerXAnchor],
			[segment.widthAnchor constraintEqualToConstant:6.0 * _unit],
			[segment.topAnchor constraintEqualToAnchor:dots[i].centerYAnchor],
			[segment.bottomAnchor constraintEqualToAnchor:dots[i + 1].centerYAnchor],
		]];
	}
}

- (void)close {
	// Nothing in the app is open at this point of setup. iOS has no call for this; the player opens the app from the Home Screen.
	NSLog(@"Closing the app from the setup screen.");
	// exit(0) runs the engine's static destructors with its threads still going, and one can end in std::terminate.
	fflush(NULL);
	_exit(0);
}

@end

static NSString *STS2Text(const char *text) {
	return text ? [NSString stringWithUTF8String:text] : @"";
}

// Updates the overlay's overrideUserInterfaceStyle when native/appearance.mm applies a preference change.
extern "C" void sts2_overlay_set_appearance(int mode) {
	if (gOverlay) {
		gOverlay.overrideUserInterfaceStyle = STS2OverlayStyleForMode(mode);
	}
}

// Shows the screen, or updates it. A negative fraction hides the bar, and no button text hides the button.
extern "C" __attribute__((visibility("default"))) void sts2_overlay_show(const char *steps, const char *title, const char *status, float fraction, const char *button) {
	if (!gOverlay) {
		UIWindow *window = STS2KeyWindow();
		if (!window) {
			return;
		}
		gOverlay = [[STS2SetupOverlay alloc] initWithFrame:window.bounds];
		[window addSubview:gOverlay];
	}
	gOverlay.overrideUserInterfaceStyle = STS2OverlayStyleForMode(sts2_appearance_override());
	[gOverlay setStepLine:STS2Text(steps)];
	gOverlay.title.text = STS2Text(title);
	gOverlay.status.text = STS2Text(status);
	gOverlay.bar.hidden = fraction < 0;
	if (fraction >= 0) {
		gOverlay.bar.progress = fraction;
	}
	NSString *label = STS2Text(button);
	BOOL hideButton = label.length == 0;
	gOverlay.dock.hidden = hideButton;
	gOverlay.button.hidden = hideButton;
	[gOverlay.button setTitle:label forState:UIControlStateNormal];
}

// Presses the button, for a run with nobody there (STS2_AUTO_TAP).
extern "C" __attribute__((visibility("default"))) void sts2_overlay_press(void) {
	[gOverlay.button sendActionsForControlEvents:UIControlEventTouchUpInside];
}

// 1 while the screen is up. native/gpu_watch.mm asks before showing "The picture stopped", so it never takes over the
// setup screen, whose warmup carries on through a stopped picture and has its own way out. Main thread only.
extern "C" __attribute__((visibility("default"))) int sts2_overlay_shown(void) {
	return gOverlay != nil;
}

// Holding the functions here keeps the linker from removing them: nothing in the app calls them
// directly, the managed host finds them by name.
__attribute__((used)) static void *volatile gOverlayExports[] = {
	(void *)&sts2_overlay_show, (void *)&sts2_overlay_press, (void *)&sts2_overlay_shown
};
