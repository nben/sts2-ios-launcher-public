"""Exercise the native preload hook's file choice without starting Mono or the game."""
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]


class GameAssemblyHookTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        cls.folder = pathlib.Path(cls.temporary.name)
        header = cls.folder / "mono/metadata/assembly.h"
        header.parent.mkdir(parents=True)
        header.write_text("""
            typedef struct { const char *name; } MonoAssemblyName;
            typedef struct { int unused; } MonoAssembly;
            typedef MonoAssembly *(*Hook)(MonoAssemblyName *, char **, void *);
            static Hook installed;
            static void mono_install_assembly_preload_hook(Hook hook, void *data) { installed = hook; }
            static const char *mono_assembly_name_get_name(MonoAssemblyName *name) { return name->name; }
            static MonoAssembly *mono_assembly_open(const char *path, void *status) {
                static MonoAssembly result;
                puts(path);
                return &result;
            }
        """)
        source = cls.folder / "hook.c"
        source.write_text('''
            #include <stdio.h>
            #include <stdlib.h>
            #include <string.h>
            static const char *test_home;
            static char *test_getenv(const char *key) {
                return strcmp(key, "HOME") == 0 ? (char *)test_home : getenv(key);
            }
            #define getenv test_getenv
            #include "game_assembly_hook.c"
            #undef getenv
            int main(int argc, char **argv) {
                test_home = argv[1];
                if (strcmp(argv[2], "unset") == 0)
                    unsetenv("STS2_MODS");
                else
                    setenv("STS2_MODS", argv[2], 1);
                unsetenv("DOTNET_MODIFIABLE_ASSEMBLIES");
                sts2_install_game_assembly_hook();
                const char *modifiable = getenv("DOTNET_MODIFIABLE_ASSEMBLIES");
                fprintf(stderr, "mods=%s modifiable=%s", getenv("STS2_MODS"), modifiable ? modifiable : "unset");
                MonoAssemblyName name = { strcmp(argv[3], "<null>") == 0 ? NULL : argv[3] };
                MonoAssemblyName *arg = strcmp(argv[3], "<null-struct>") == 0 ? NULL : &name;
                return installed(arg, NULL, NULL) ? 0 : 2;
            }
        ''')
        cls.executable = cls.folder / "hook"
        compiler = shutil.which("clang")
        if not compiler:
            raise unittest.SkipTest("clang is needed for the native preload hook check")
        subprocess.run([compiler, "-I", str(cls.folder), "-I", str(ROOT / "tools/mono"),
                        str(source), "-o", str(cls.executable)], check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        cls.temporary.cleanup()

    def setUp(self):
        self.home = self.folder / self._testMethodName
        self.game = self.home / "Documents/game"
        self.game.mkdir(parents=True)
        (self.game / "sts2.dll").write_bytes(b"woven")

    def load(self, mode, name="sts2"):
        return subprocess.run([str(self.executable), str(self.home), mode, name],
                              capture_output=True, text=True)

    def saved_choice(self, text):
        launcher = self.home / "Documents/launcher"
        launcher.mkdir(parents=True)
        (launcher / "mods-enabled").write_text(text)

    def test_saved_choice_on_maps_woven_assembly_and_allows_updates(self):
        self.saved_choice("1\n")
        result = self.load("unset")
        self.assertEqual(result.stdout.strip(), str(self.game / "sts2.dll"))
        self.assertEqual(result.stderr, "mods=1 modifiable=debug")

    def test_launch_value_wins_over_the_saved_choice(self):
        self.saved_choice("1\n")
        (self.game / "sts2.unmodded.dll").write_bytes(b"plain")
        result = self.load("0")
        self.assertEqual(result.stdout.strip(), str(self.game / "sts2.unmodded.dll"))
        self.assertEqual(result.stderr, "mods=0 modifiable=unset")

    def test_off_and_default_map_plain_assembly(self):
        (self.game / "sts2.unmodded.dll").write_bytes(b"plain")
        for mode in ("unset", "0", "invalid"):
            with self.subTest(mode=mode):
                result = self.load(mode)
                self.assertEqual(result.returncode, 0)
                self.assertEqual(result.stdout.strip(), str(self.game / "sts2.unmodded.dll"))
                self.assertEqual(result.stderr, "mods=0 modifiable=unset")

    def test_on_maps_woven_assembly(self):
        result = self.load("1")
        self.assertEqual(result.returncode, 0)
        self.assertEqual(result.stdout.strip(), str(self.game / "sts2.dll"))
        self.assertEqual(result.stderr, "mods=1 modifiable=debug")

    def test_missing_plain_never_falls_back_to_woven(self):
        result = self.load("0")
        self.assertEqual(result.returncode, 2)
        self.assertEqual(result.stdout, "")

    def test_other_game_dependencies_still_resolve(self):
        (self.game / "Dependency.dll").write_bytes(b"dependency")
        result = self.load("0", "Dependency")
        self.assertEqual(result.returncode, 0)
        self.assertEqual(result.stdout.strip(), str(self.game / "Dependency.dll"))

    def test_null_empty_and_traversal_names_are_refused(self):
        (self.home / "Documents/evil.dll").write_bytes(b"evil")
        sub = self.game / "sub"
        sub.mkdir()
        (sub / "evil.dll").write_bytes(b"evil")
        for bad in ("<null-struct>", "<null>", "", "../evil", "..", "a..b", "sub/evil", r"sub\evil"):
            with self.subTest(name=bad):
                result = self.load("0", bad)
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stdout, "")
