// The Files picker behind the launcher's "Import from Files" button and the game's Mods screen
// "Add mod from Files" button, and the .zip files iOS hands the app from Open In and the Share Sheet.
//
// The managed host (STS2Mobile.Platform/FilesPicker.cs, used by STS2Mobile.FullGame/Launcher.Mods.cs
// and STS2Mobile.GameHost/ModImportFlow.cs) looks the sts2_mod_import_* functions up in the app by
// name. sts2_mod_import_pick opens iOS's document picker for one .zip; the picker copies the chosen
// file into the app's own temporary folder, so the app never holds a reference into another app's
// storage. The host asks sts2_mod_import_poll each frame until the player has chosen a file or
// closed the picker. A .zip from Open In waits in a slot of its own, read with
// sts2_mod_import_poll_incoming, so it is never taken for the answer to a picker opened for something
// else, such as save backups. Everything here runs on the main thread: the host calls from the
// engine's main loop, and UIKit calls the delegate and the scene delegate there.
//
// Nothing is checked here. The host checks the archive (STS2Mobile.Platform/ModPackageImport.cs,
// with the pack check in STS2Mobile.Platform/ModImport.cs) before anything is stored.
#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

// sts2_mod_import_poll results; FilesPicker.PollResult (STS2Mobile.Platform/FilesPicker.cs) holds the same values.
enum {
	kImportFailed = -1,
	kImportIdle = 0,
	kImportPicked = 1,
	kImportCancelled = 2,
};

// A file handed over by the picker or by Open In: the result sts2_mod_import_poll* returns next, and
// the file's path for kImportPicked.
typedef struct {
	int state;
	NSString *path;
} ImportSlot;

static ImportSlot gPicked = {kImportIdle, nil};
static ImportSlot gIncoming = {kImportIdle, nil};
static BOOL gPickerOpen = NO;

static BOOL IsDirectory(NSURL *url) {
	NSNumber *directory = nil;
	return [url getResourceValue:&directory forKey:NSURLIsDirectoryKey error:nil] && directory.boolValue;
}

// Deletes a file the host was never given, so it does not stay in the temporary folder.
static void DropWaiting(ImportSlot *slot) {
	if (slot->state == kImportPicked && slot->path) {
		[NSFileManager.defaultManager removeItemAtPath:slot->path error:nil];
	}
	slot->state = kImportIdle;
	slot->path = nil;
}

static void Hold(ImportSlot *slot, int state, NSString *path) {
	DropWaiting(slot);
	slot->state = state;
	slot->path = path;
}

// Hands the slot's result over once, as sts2_mod_import_poll describes.
static int Take(ImportSlot *slot, char *buffer, int capacity) {
	int state = slot->state;
	NSString *path = slot->path;
	slot->state = kImportIdle;
	slot->path = nil;
	if (state != kImportPicked) {
		return state;
	}
	const char *utf8 = path.fileSystemRepresentation;
	size_t length = utf8 ? strlen(utf8) : 0;
	if (!utf8 || !buffer || capacity <= 0 || length + 1 > (size_t)capacity) {
		[NSFileManager.defaultManager removeItemAtPath:path error:nil];
		return kImportFailed;
	}
	memcpy(buffer, utf8, length + 1);
	return kImportPicked;
}

@interface STS2ModImportPicker : NSObject <UIDocumentPickerDelegate>
@end

@implementation STS2ModImportPicker

- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls {
	gPickerOpen = NO;
	NSURL *url = urls.firstObject;
	if (url.isFileURL && url.path.length && !IsDirectory(url)) {
		Hold(&gPicked, kImportPicked, url.path);
	} else {
		// The picker made this copy for the app, so it is the app's to delete.
		if (url.isFileURL) {
			[NSFileManager.defaultManager removeItemAtURL:url error:nil];
		}
		Hold(&gPicked, url ? kImportFailed : kImportCancelled, nil);
	}
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller {
	gPickerOpen = NO;
	Hold(&gPicked, kImportCancelled, nil);
}

@end

static STS2ModImportPicker *gPickerDelegate = nil;

// Also used by native/file_share.mm.
UIViewController *STS2TopViewController(void) {
	for (UIScene *scene in UIApplication.sharedApplication.connectedScenes) {
		if (![scene isKindOfClass:UIWindowScene.class] || scene.activationState != UISceneActivationStateForegroundActive) {
			continue;
		}
		for (UIWindow *window in ((UIWindowScene *)scene).windows) {
			if (!window.isKeyWindow) {
				continue;
			}
			UIViewController *top = window.rootViewController;
			while (top.presentedViewController) {
				top = top.presentedViewController;
			}
			return top;
		}
	}
	return nil;
}

// 1 when the picker was opened, 0 when one is already open, -1 when there is nothing to show it on.
extern "C" __attribute__((visibility("default"))) int sts2_mod_import_pick(void) {
	if (gPickerOpen) {
		return 0;
	}
	UIViewController *top = STS2TopViewController();
	if (!top) {
		return -1;
	}
	if (!gPickerDelegate) {
		gPickerDelegate = [STS2ModImportPicker new];
	}
	UIDocumentPickerViewController *picker =
			[[UIDocumentPickerViewController alloc] initForOpeningContentTypes:@[ UTTypeZIP ] asCopy:YES];
	picker.allowsMultipleSelection = NO;
	picker.delegate = gPickerDelegate;
	DropWaiting(&gPicked);
	gPickerOpen = YES;
	[top presentViewController:picker animated:YES completion:nil];
	return 1;
}

// The picker's answer. kImportIdle while nothing has happened, kImportCancelled when the picker was
// closed without a file, kImportPicked when a file was chosen: its path is written to buffer as UTF-8
// with a terminating zero. kImportFailed when the choice was not a file or the path does not fit; the
// file is then deleted. A returned result is cleared, so each file is handed over once.
extern "C" __attribute__((visibility("default"))) int sts2_mod_import_poll(char *buffer, int capacity) {
	return Take(&gPicked, buffer, capacity);
}

// The .zip from Open In or the Share Sheet, with the results of sts2_mod_import_poll; never
// kImportCancelled.
extern "C" __attribute__((visibility("default"))) int sts2_mod_import_poll_incoming(char *buffer, int capacity) {
	return Take(&gIncoming, buffer, capacity);
}

// A .zip iOS hands the app from Open In or the Share Sheet, called by the scene delegate
// (native/scene_lifecycle.mm). iOS has usually copied it into the app's Documents/Inbox already. It is
// moved into the temporary folder, where the host deletes it after the import as it does the picker's
// copy, and sts2_mod_import_poll_incoming hands it over. One that arrives while another waits replaces
// it, and the waiting copy is deleted.
extern "C" void sts2_mod_import_receive(NSURL *url) {
	if (!url.isFileURL) {
		return;
	}
	NSString *name = [NSString stringWithFormat:@"incoming-%@.zip", NSUUID.UUID.UUIDString];
	NSURL *target = [NSURL fileURLWithPath:[NSTemporaryDirectory() stringByAppendingPathComponent:name]];
	NSFileManager *files = NSFileManager.defaultManager;
	NSError *error = nil;
	BOOL scoped = [url startAccessingSecurityScopedResource];
	BOOL directory = IsDirectory(url);
	BOOL taken = !directory
			&& ([files moveItemAtURL:url toURL:target error:&error] || [files copyItemAtURL:url toURL:target error:&error]);
	if (scoped) {
		[url stopAccessingSecurityScopedResource];
	}
	if (!taken) {
		NSLog(@"Incoming mod file not taken: %@", directory ? @"it is a folder" : error.localizedDescription);
	}
	// What iOS left in the Inbox is the app's own copy, so it goes whether or not it was taken; a file
	// opened in place belongs to another app and is never touched.
	NSURL *inbox = [[files URLsForDirectory:NSDocumentDirectory inDomains:NSUserDomainMask].firstObject URLByAppendingPathComponent:@"Inbox"];
	NSString *inboxPath = inbox.URLByResolvingSymlinksInPath.path;
	if (inboxPath && [url.URLByDeletingLastPathComponent.URLByResolvingSymlinksInPath.path isEqualToString:inboxPath]) {
		[files removeItemAtURL:url error:nil];
	}
	Hold(&gIncoming, taken ? kImportPicked : kImportFailed, taken ? target.path : nil);
}

// Holding the functions here keeps the linker from removing them: nothing in the app calls them
// directly, the managed host finds them by name.
__attribute__((used)) static void *volatile gModImportExports[] = {
	(void *)&sts2_mod_import_pick, (void *)&sts2_mod_import_poll, (void *)&sts2_mod_import_poll_incoming
};
