#import <Foundation/Foundation.h>
#include <string.h>

// The version and build iOS has for the app, tab separated, from the Info.plist the build wrote (the release workflow sets both).
extern "C" __attribute__((used, visibility("default"))) const char *sts2_app_version(void) {
	static char text[128];
	static dispatch_once_t once;
	dispatch_once(&once, ^{
		NSDictionary *info = NSBundle.mainBundle.infoDictionary;
		NSString *version = info[@"CFBundleShortVersionString"] ?: @"";
		NSString *build = info[@"CFBundleVersion"] ?: @"";
		strlcpy(text, [NSString stringWithFormat:@"%@\t%@", version, build].UTF8String, sizeof text);
	});
	return text;
}
