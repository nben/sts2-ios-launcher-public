"""Exercise when the access check shim lets a method reach a member Mono refuses, without starting Mono."""
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
ATTRIBUTE = "System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute"


class AccessChecksTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        folder = pathlib.Path(cls.temporary.name)
        (folder / "mono/metadata").mkdir(parents=True)
        for header in ("assembly.h", "class.h", "image.h", "loader.h", "metadata.h", "reflection.h"):
            (folder / "mono/metadata" / header).write_text("")
        source = folder / "shim.c"
        source.write_text('''
            #include <stdint.h>
            #include <stdio.h>
            #include <stdlib.h>
            #include <string.h>
            typedef int mono_bool;
            typedef struct MonoImage MonoImage;
            typedef struct { const char *name_space, *name; MonoImage *image; } MonoClass;
            typedef struct { MonoClass *klass; } MonoMethod;
            typedef struct { MonoClass *parent; } MonoClassField;
            typedef struct { const char *name; } MonoAssemblyName;
            typedef struct { MonoMethod *ctor; uint32_t data_size; const unsigned char *data; } MonoCustomAttrEntry;
            typedef struct { int num_attrs; int cached; MonoImage *image; MonoCustomAttrEntry attrs[8]; } MonoCustomAttrInfo;
            typedef struct { MonoAssemblyName name; MonoCustomAttrInfo *attributes; } MonoAssembly;
            struct MonoImage { MonoAssembly *assembly; };
            static int mono_allows;
            static mono_bool mono_method_can_access_method (MonoMethod *m, MonoMethod *c) { (void)m; (void)c; return mono_allows; }
            static mono_bool mono_method_can_access_field (MonoMethod *m, MonoClassField *f) { (void)m; (void)f; return mono_allows; }
            static MonoAssembly *mono_image_get_assembly (MonoImage *image) { return image->assembly; }
            static MonoImage *mono_class_get_image (MonoClass *klass) { return klass->image; }
            static MonoAssemblyName *mono_assembly_get_name (MonoAssembly *assembly) { return &assembly->name; }
            static const char *mono_assembly_name_get_name (MonoAssemblyName *name) { return name->name; }
            static MonoCustomAttrInfo *mono_custom_attrs_from_assembly (MonoAssembly *assembly) { return assembly->attributes; }
            static void mono_custom_attrs_free (MonoCustomAttrInfo *attributes) { (void)attributes; }
            static MonoClass *mono_method_get_class (MonoMethod *method) { return method->klass; }
            static MonoClass *mono_field_get_parent (MonoClassField *field) { return field->parent; }
            static const char *mono_class_get_name (MonoClass *klass) { return klass->name; }
            static const char *mono_class_get_namespace (MonoClass *klass) { return klass->name_space; }
            static unsigned char blobs[8][128];
            static uint32_t blob_sizes[8];
            static int blob_count;
            static uint32_t mono_metadata_decode_value (const char *ptr, const char **rptr) {
                const unsigned char *p = (const unsigned char *)ptr;
                const unsigned char *end = NULL;
                for (int k = 0; k < blob_count; k++) {
                    if (p >= blobs[k] && p < blobs[k] + blob_sizes[k]) {
                        end = blobs[k] + blob_sizes[k];
                        break;
                    }
                }
                if (!end) _Exit(99);
                uint8_t lead = p[0];
                uint32_t need = (lead & 0x80) == 0 ? 1 : (lead & 0xC0) == 0x80 ? 2 : 4;
                if ((size_t)(end - p) < need) _Exit(99);
                *rptr = ptr + need;
                if (need == 1) return lead;
                if (need == 2) return ((uint32_t)(lead & 0x3F) << 8) | p[1];
                return ((uint32_t)(lead & 0x1F) << 24) | ((uint32_t)p[1] << 16) | ((uint32_t)p[2] << 8) | p[3];
            }
            #include "access_checks.c"

            // shim method|field allowed|refused <member's assembly> [<namespace>.<class>=<argument>|<null>|<null-data>|raw:<hex>]...
            int main (int argc, char **argv) {
                static MonoCustomAttrInfo attributes;
                static MonoClass types[8];
                static MonoMethod constructors[8];
                MonoAssembly accessing = { { "MonoMod" }, &attributes }, accessed = { { argv[3] }, NULL };
                MonoImage accessing_image = { &accessing }, accessed_image = { &accessed };
                MonoClass copy = { "", "DMD", &accessing_image }, owner = { "Game", "Model", &accessed_image };
                MonoMethod method = { &copy }, called = { &owner };
                MonoClassField field = { &owner };
                mono_allows = strcmp (argv[2], "allowed") == 0;
                for (int i = 4; i < argc; i++) {
                    char *type = strdup (argv[i]), *argument = strchr (type, '=');
                    *argument++ = 0;
                    char *dot = strrchr (type, '.');
                    *dot = 0;
                    types[i - 4] = (MonoClass){ type, dot + 1, &accessing_image };
                    constructors[i - 4] = (MonoMethod){ &types[i - 4] };
                    unsigned char *blob = blobs[i - 4];
                    if (strcmp (argument, "<null-data>") == 0) {
                        attributes.attrs[attributes.num_attrs++] = (MonoCustomAttrEntry){ &constructors[i - 4], 8, NULL };
                    } else if (strncmp (argument, "raw:", 4) == 0) {
                        const char *hex = argument + 4;
                        size_t n = strlen (hex) / 2;
                        for (size_t j = 0; j < n; j++) {
                            unsigned int byte = 0;
                            sscanf (hex + j * 2, "%2x", &byte);
                            blob[j] = (unsigned char)byte;
                        }
                        blob_sizes[i - 4] = (uint32_t)n;
                        blob_count = i - 3;
                        attributes.attrs[attributes.num_attrs++] = (MonoCustomAttrEntry){ &constructors[i - 4], (uint32_t)n, blob };
                    } else {
                        size_t length = strcmp (argument, "<null>") ? strlen (argument) : 0;
                        blob[0] = 1; blob[1] = 0; blob[2] = length ? (unsigned char)length : 0xFF;
                        memcpy (blob + 3, argument, length);
                        uint32_t size = (uint32_t)length + 5;
                        blob_sizes[i - 4] = size;
                        blob_count = i - 3;
                        attributes.attrs[attributes.num_attrs++] = (MonoCustomAttrEntry){ &constructors[i - 4], size, blob };
                    }
                }
                mono_bool can = strcmp (argv[1], "field") == 0 ? sts2_can_access_field (&method, &field) : sts2_can_access_method (&method, &called);
                return can ? 0 : 1;
            }
        ''')
        cls.executable = folder / "shim"
        compiler = shutil.which("clang")
        if not compiler:
            raise unittest.SkipTest("clang is needed for the access check shim")
        subprocess.run([compiler, "-I", str(folder), "-I", str(ROOT / "tools/mono"), str(source), "-o", str(cls.executable)],
                       check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        cls.temporary.cleanup()

    def can_access(self, *attributes, member="method", mono="refused", assembly="sts2"):
        result = subprocess.run([str(self.executable), member, mono, assembly, *attributes])
        self.assertNotEqual(result.returncode, 99, "mono_metadata_decode_value read past entry->data_size")
        return result.returncode == 0

    def test_what_mono_allows_stays_allowed(self):
        self.assertTrue(self.can_access(mono="allowed"))
        self.assertTrue(self.can_access(member="field", mono="allowed"))

    def test_the_attribute_naming_the_assembly_reaches_what_mono_refuses(self):
        self.assertTrue(self.can_access(f"{ATTRIBUTE}=sts2"))
        self.assertTrue(self.can_access(f"{ATTRIBUTE}=0Harmony", f"{ATTRIBUTE}=sts2", member="field"))
        self.assertFalse(self.can_access())

    def test_the_name_is_read_as_mono_reads_it(self):
        self.assertTrue(self.can_access(f"{ATTRIBUTE}=STS2, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"))

    def test_another_name_or_attribute_does_not(self):
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=sts2x"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=<null>"))
        self.assertFalse(self.can_access("MonoMod.IgnoresAccessChecksToAttribute=sts2"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=sts2", assembly="GodotSharp", member="field"))

    def test_multibyte_lengths_and_truncated_or_null_blobs_are_handled_safely(self):
        sts2_hex = b"sts2".hex()
        self.assertTrue(self.can_access(f"{ATTRIBUTE}=raw:01008004{sts2_hex}0000"))
        self.assertTrue(self.can_access(f"{ATTRIBUTE}=raw:0100c0000004{sts2_hex}0000"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=<null-data>"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=raw:010080"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=raw:0100c000"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=raw:0100c00000"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=raw:0100dfffffff"))
        self.assertFalse(self.can_access(f"{ATTRIBUTE}=raw:01008005{sts2_hex}"))


if __name__ == "__main__":
    unittest.main()
