// Loads game assemblies from the app's data folder, since the app holds no game files. Linked into the Mono library by
// tools/mono/build_mono.py.
//
// Mono asks this after it has searched the embedded assemblies, so a file here can never replace an assembly of the app.
// The hook is in place before managed code runs, because a reference that fails once stays failed for that image.
// Mono maps the file, so its image is page aligned and keeps its exception clauses (workaround 8).
#include <ctype.h>
#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <mono/metadata/assembly.h>

static MonoAssembly *
sts2_load_game_assembly (MonoAssemblyName *name, char **assemblies_path, void *user_data)
{
    const char *home = getenv ("HOME");
    const char *assembly = name ? mono_assembly_name_get_name (name) : NULL;
    if (!assembly || !assembly[0] || strchr (assembly, '/') || strchr (assembly, '\\') || strstr (assembly, ".."))
        return NULL;
    const char *mods = getenv ("STS2_MODS");
    // Never fall back to a woven assembly when mods are off. The selected file is still mapped by Mono.
    if (strcmp (assembly, "sts2") == 0 && (!mods || strcmp (mods, "1") != 0))
        assembly = "sts2.unmodded";
    char path[PATH_MAX];
    struct stat file;
    int written = home ? snprintf (path, sizeof path, "%s/Documents/game/%s.dll", home, assembly) : -1;
    if (written < 0 || written >= (int)sizeof path)
        return NULL;
    if (stat (path, &file) != 0 || !S_ISREG (file.st_mode))
        return NULL;
    return mono_assembly_open (path, NULL);
}

// The launcher's mods switch, read here because hot reload has to be chosen before the runtime starts. A launch may set
// STS2_MODS to 1 or 0 itself; otherwise the saved choice counts (ModLaunchSettings in STS2Mobile.Platform, which reads
// the value set here).
static int
sts2_mods_on (const char *home)
{
    const char *mods = getenv ("STS2_MODS");
    if (mods && (strcmp (mods, "1") == 0 || strcmp (mods, "0") == 0))
        return mods[0] == '1';
    char path[PATH_MAX], text[16] = { 0 };
    if (!home || snprintf (path, sizeof path, "%s/Documents/launcher/mods-enabled", home) >= (int)sizeof path)
        return 0;
    FILE *file = fopen (path, "r");
    if (!file)
        return 0;
    size_t length = fread (text, 1, sizeof text - 1, file);
    fclose (file);
    size_t start = 0;
    while (start < length && isspace ((unsigned char)text[start]))
        start++;
    while (length > start && isspace ((unsigned char)text[length - 1]))
        length--;
    return length - start == 1 && text[start] == '1';
}

__attribute__((constructor)) static void
sts2_install_game_assembly_hook (void)
{
    int mods = sts2_mods_on (getenv ("HOME"));
    setenv ("STS2_MODS", mods ? "1" : "0", 1);
    // Mods patch the game with hot reload updates, since iOS allows no JIT. Only an assembly marked
    // updatable takes one, and preparation marks only the mods-on sts2.dll.
    if (mods)
        setenv ("DOTNET_MODIFIABLE_ASSEMBLIES", "debug", 1);
    mono_install_assembly_preload_hook (sts2_load_game_assembly, NULL);
}
