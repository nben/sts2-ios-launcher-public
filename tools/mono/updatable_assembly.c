// Linked into the Mono library by tools/mono/build_mono.py, then mono_library.patch_updatable_assembly points the hot reload
// component's three mono_assembly_is_jit_optimizer_disabled calls here (one in hot_reload_apply_changes, which refuses an
// update otherwise, and two in hot_reload_no_inline, which keeps the interpreter from inlining across such an assembly).
//
// Mono 10.0.12 lets only an assembly built with DebuggableAttribute(DisableOptimizations) take hot reload updates. Mods patch
// their own methods and each other's with updates, and some check their files' hashes,
// so a mod cannot be rewritten to carry the attribute. An assembly loaded from the app's data folder, where the game and the
// mods are, takes updates as it is. Embedded assemblies are not loaded from there, so the app's own code takes no updates.
#include <stdlib.h>
#include <string.h>
#include <mono/metadata/assembly.h>
#include <mono/metadata/image.h>

extern int mono_assembly_is_jit_optimizer_disabled (MonoAssembly *assembly);

// iOS reaches the data folder both as /var/... and by its real path, /private/var/...
static const char *
without_private (const char *path)
{
    return strncmp (path, "/private/", 9) == 0 ? path + 8 : path;
}

__attribute__((used)) int
sts2_assembly_takes_updates (MonoAssembly *assembly)
{
    if (mono_assembly_is_jit_optimizer_disabled (assembly))
        return 1;
    // A start without mods loads the plain game assembly, which must keep the interpreter's inlining. The launcher may turn
    // mods off for one start after the hook turned hot reload on, so the switch is read here rather than once.
    const char *mods = getenv ("STS2_MODS");
    if (!mods || strcmp (mods, "1") != 0)
        return 0;
    const char *home = getenv ("HOME");
    const char *file = mono_image_get_filename (mono_assembly_get_image (assembly));
    if (!home || !*home || !file)
        return 0;
    home = without_private (home);
    file = without_private (file);
    size_t length = strlen (home);
    return strncmp (file, home, length) == 0 && file[length] == '/';
}
