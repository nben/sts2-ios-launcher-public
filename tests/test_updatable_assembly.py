"""Exercise which assemblies the hot reload shim lets take updates, without starting Mono."""
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]


class UpdatableAssemblyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        folder = pathlib.Path(cls.temporary.name)
        for header in ("assembly.h", "image.h"):
            (folder / "mono/metadata").mkdir(parents=True, exist_ok=True)
            (folder / "mono/metadata" / header).write_text("")
        source = folder / "shim.c"
        source.write_text('''
            #include <stdio.h>
            typedef struct { const char *file; int marked; } MonoAssembly;
            typedef MonoAssembly MonoImage;
            static MonoImage *mono_assembly_get_image (MonoAssembly *assembly) { return assembly; }
            static const char *mono_image_get_filename (MonoImage *image) { return image->file; }
            #include "updatable_assembly.c"
            int mono_assembly_is_jit_optimizer_disabled (MonoAssembly *assembly) { return assembly->marked; }
            int main (int argc, char **argv) {
                MonoAssembly assembly = { argv[1][0] ? argv[1] : NULL, argv[2][0] == '1' };
                return sts2_assembly_takes_updates (&assembly) ? 0 : 1;
            }
        ''')
        cls.executable = folder / "shim"
        compiler = shutil.which("clang")
        if not compiler:
            raise unittest.SkipTest("clang is needed for the hot reload shim check")
        subprocess.run([compiler, "-I", str(folder), "-I", str(ROOT / "tools/mono"), str(source), "-o", str(cls.executable)],
                       check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        cls.temporary.cleanup()

    def takes_updates(self, file, home="/var/mobile/Containers/Data/Application/A", marked=False, mods="1"):
        environment = {} if home is None else {"HOME": home}
        if mods is not None:
            environment["STS2_MODS"] = mods
        result = subprocess.run([str(self.executable), file, "1" if marked else "0"], env=environment)
        return result.returncode == 0

    def test_a_mod_in_the_data_folder_takes_updates(self):
        self.assertTrue(self.takes_updates("/var/mobile/Containers/Data/Application/A/Documents/mods/M/M.dll"))

    def test_either_form_of_the_data_folder_counts(self):
        self.assertTrue(self.takes_updates("/private/var/mobile/Containers/Data/Application/A/Documents/mods/M/M.dll"))
        self.assertTrue(self.takes_updates("/var/mobile/Containers/Data/Application/A/Documents/game/sts2.dll",
                                           home="/private/var/mobile/Containers/Data/Application/A"))

    def test_the_app_bundle_and_embedded_assemblies_do_not(self):
        self.assertFalse(self.takes_updates("/var/containers/Bundle/Application/B/FullGame.app/M.dll"))
        self.assertFalse(self.takes_updates("System.Private.CoreLib.dll"))
        self.assertFalse(self.takes_updates(""))

    def test_a_folder_that_only_starts_like_home_does_not(self):
        self.assertFalse(self.takes_updates("/var/mobile/Containers/Data/Application/AB/Documents/mods/M/M.dll"))

    def test_without_home_only_a_marked_assembly_does(self):
        self.assertFalse(self.takes_updates("/var/mobile/Containers/Data/Application/A/M.dll", home=None))
        self.assertTrue(self.takes_updates("System.Private.CoreLib.dll", home=None, marked=True))


    def test_a_start_without_mods_keeps_the_plain_game_assembly_as_it_is(self):
        plain = "/var/mobile/Containers/Data/Application/A/Documents/game/sts2.unmodded.dll"
        self.assertFalse(self.takes_updates(plain, mods="0"))
        self.assertFalse(self.takes_updates(plain, mods=None))
        self.assertTrue(self.takes_updates("System.Private.CoreLib.dll", marked=True, mods="0"))


if __name__ == "__main__":
    unittest.main()
