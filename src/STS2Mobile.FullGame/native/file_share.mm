// iOS's share sheet for one file, behind the launcher's "Share game log" and "Export saves" buttons. The managed host
// (STS2Mobile.Platform/ShareSheet.cs) looks sts2_share_file up in the app by name and calls it from the
// engine's main loop, which is UIKit's main thread.
#import <UIKit/UIKit.h>

// native/mod_import.mm: the view controller a sheet is presented on.
UIViewController *STS2TopViewController(void);

// 1 when the sheet was opened, -1 when there is no such file or nothing to show it on.
extern "C" __attribute__((visibility("default"))) int sts2_share_file(const char *path) {
	NSString *file = path ? [NSString stringWithUTF8String:path] : nil;
	UIViewController *top = STS2TopViewController();
	if (!file.length || ![NSFileManager.defaultManager fileExistsAtPath:file] || !top) {
		return -1;
	}
	UIActivityViewController *sheet = [[UIActivityViewController alloc] initWithActivityItems:@[ [NSURL fileURLWithPath:file] ]
																		applicationActivities:nil];
	// On iPad the sheet is a popover and must be anchored, or presenting it throws.
	UIPopoverPresentationController *popover = sheet.popoverPresentationController;
	if (popover) {
		popover.sourceView = top.view;
		popover.sourceRect = CGRectMake(CGRectGetMidX(top.view.bounds), CGRectGetMidY(top.view.bounds), 0, 0);
		popover.permittedArrowDirections = 0;
	}
	[top presentViewController:sheet animated:YES completion:nil];
	return 1;
}

// Holding the function here keeps the linker from removing it: the managed host finds it by name.
__attribute__((used)) static void *volatile gFileShareExports[] = {
	(void *)&sts2_share_file
};
