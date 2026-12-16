"""Exercise native/mod_import.mm's hand-over of picked and Open In files, built for Mac Catalyst so it runs on the Mac."""
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
NATIVE = ROOT / "src/STS2Mobile.FullGame/native"

# Each argument is one step: "receive:<path>" hands a file over as Open In does, "picker" and "incoming" poll the two slots
# with room for any path, "incoming-small" polls with room for none. Each poll prints its result and path.
# NSTemporaryDirectory ignores TMPDIR on the Mac, so the driver points it at the test's folder.
DRIVER = """
#import <UIKit/UIKit.h>
static NSString *TestTemporaryDirectory(void) { return @(getenv("TEST_TMP")); }
#define NSTemporaryDirectory TestTemporaryDirectory
#include "mod_import.mm"
int main(int argc, char **argv) {
	@autoreleasepool {
		for (int i = 1; i < argc; i++) {
			NSString *step = @(argv[i]);
			if ([step hasPrefix:@"receive:"]) {
				sts2_mod_import_receive([NSURL fileURLWithPath:[step substringFromIndex:8]]);
				continue;
			}
			char buffer[4096] = {0};
			int capacity = [step isEqualToString:@"incoming-small"] ? 4 : (int)sizeof buffer;
			int result = [step isEqualToString:@"picker"] ? sts2_mod_import_poll(buffer, capacity)
					: sts2_mod_import_poll_incoming(buffer, capacity);
			printf("%d %s\\n", result, result == 1 ? buffer : "-");
		}
	}
	return 0;
}
"""

PICKED, IDLE, FAILED = 1, 0, -1


class ModImportNativeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        xcrun = shutil.which("xcrun")
        if not xcrun:
            raise unittest.SkipTest("Xcode is needed for the native import check")
        cls.temporary = tempfile.TemporaryDirectory()
        cls.folder = pathlib.Path(cls.temporary.name)
        (cls.folder / "driver.mm").write_text(DRIVER)
        cls.executable = cls.folder / "driver"
        sdk = subprocess.run([xcrun, "--sdk", "macosx", "--show-sdk-path"], check=True, capture_output=True, text=True).stdout.strip()
        subprocess.run([xcrun, "clang++", "-target", "arm64-apple-ios17.0-macabi", "-fobjc-arc", "-isysroot", sdk,
                        "-iframework", sdk + "/System/iOSSupport/System/Library/Frameworks", "-I", str(NATIVE),
                        str(cls.folder / "driver.mm"), "-framework", "UIKit", "-framework", "UniformTypeIdentifiers",
                        "-o", str(cls.executable)], check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        cls.temporary.cleanup()

    def setUp(self):
        self.root = self.folder / self._testMethodName
        self.home = self.root / "home"
        self.inbox = self.home / "Documents/Inbox"
        self.inbox.mkdir(parents=True)
        self.tmp = self.root / "tmp"
        self.tmp.mkdir()
        self.elsewhere = self.root / "elsewhere"
        self.elsewhere.mkdir()

    def run_steps(self, *steps):
        environment = {"CFFIXED_USER_HOME": str(self.home), "HOME": str(self.home), "TEST_TMP": str(self.tmp)}
        result = subprocess.run([str(self.executable), *steps], env=environment, capture_output=True, text=True, check=True)
        return [(int(code), path) for code, path in (line.split(" ", 1) for line in result.stdout.splitlines())]

    def zip_in(self, folder, name, content=b"PK"):
        path = folder / name
        path.write_bytes(content)
        return path

    def incoming_files(self):
        return sorted(path.name for path in self.tmp.glob("incoming-*.zip"))

    def test_open_in_file_is_never_the_pickers_answer(self):
        sent = self.zip_in(self.inbox, "mod.zip", b"mod")
        results = self.run_steps("receive:" + str(sent), "picker", "incoming")
        self.assertEqual(results[0], (IDLE, "-"))
        self.assertEqual(results[1][0], PICKED)
        self.assertEqual(pathlib.Path(results[1][1]).read_bytes(), b"mod")
        self.assertFalse(sent.exists())

    def test_a_second_open_in_file_replaces_and_deletes_the_waiting_one(self):
        first = self.zip_in(self.inbox, "first.zip", b"first")
        second = self.zip_in(self.inbox, "second.zip", b"second")
        results = self.run_steps("receive:" + str(first), "receive:" + str(second), "incoming", "incoming")
        self.assertEqual(results[0][0], PICKED)
        self.assertEqual(pathlib.Path(results[0][1]).read_bytes(), b"second")
        self.assertEqual(results[1], (IDLE, "-"))
        self.assertEqual(len(self.incoming_files()), 1)

    def test_a_path_that_does_not_fit_fails_and_deletes_the_file(self):
        sent = self.zip_in(self.inbox, "mod.zip")
        self.assertEqual(self.run_steps("receive:" + str(sent), "incoming-small", "incoming"), [(FAILED, "-"), (IDLE, "-")])
        self.assertEqual(self.incoming_files(), [])

    def test_a_folder_is_refused_and_the_inbox_copy_removed(self):
        folder = self.inbox / "folder.zip"
        (folder / "inside").mkdir(parents=True)
        self.assertEqual(self.run_steps("receive:" + str(folder), "incoming"), [(FAILED, "-")])
        self.assertFalse(folder.exists())
        self.assertEqual(self.incoming_files(), [])

    def test_a_folder_outside_the_inbox_is_refused_and_left_alone(self):
        folder = self.elsewhere / "folder.zip"
        folder.mkdir()
        self.assertEqual(self.run_steps("receive:" + str(folder), "incoming"), [(FAILED, "-")])
        self.assertTrue(folder.exists())


if __name__ == "__main__":
    unittest.main()
