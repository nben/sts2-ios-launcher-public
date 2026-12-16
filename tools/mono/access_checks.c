// Linked into the Mono library by tools/mono/build_mono.py, then mono_library.patch_access_checks points the interpreter's
// three access checks here: a call or ldftn (interp_transform_call, generate_code) and a field (interp_field_from_token).
//
// Harmony runs a patched method as a copy that MonoMod writes into an assembly of its own, which names each assembly the
// copy reaches in an IgnoresAccessChecksToAttribute. CoreCLR then skips every access check into those assemblies. Mono
// 10.0.12 skips only those for private and internal members and types (class.c, can_access_member and can_access_type), so
// a copied game method that calls a protected member of the game or sets a protected field throws MethodAccessException or
// FieldAccessException. Here the attribute covers every member, as on CoreCLR. Mono reads it the same way
// (assembly.c, mono_assembly_load_friends): matched by its class's name and namespace, its name compared without case.
#include <ctype.h>
#include <stdint.h>
#include <string.h>
#include <strings.h>
#include <mono/metadata/assembly.h>
#include <mono/metadata/class.h>
#include <mono/metadata/image.h>
#include <mono/metadata/loader.h>
#include <mono/metadata/metadata.h>
#include <mono/metadata/reflection.h>

// The argument is an assembly name, whose simple name ends at the first comma.
static int
names_assembly (const char *text, uint32_t length, const char *name)
{
    const char *comma = memchr (text, ',', length);
    if (comma)
        length = (uint32_t)(comma - text);
    while (length && isspace ((unsigned char)text[length - 1]))
        length--;
    return strlen (name) == length && strncasecmp (text, name, length) == 0;
}

static int
ignores_access_checks_to (MonoClass *accessing, MonoClass *accessed)
{
    MonoAssembly *from = mono_image_get_assembly (mono_class_get_image (accessing));
    MonoAssembly *to = mono_image_get_assembly (mono_class_get_image (accessed));
    const char *name = to ? mono_assembly_name_get_name (mono_assembly_get_name (to)) : NULL;
    MonoCustomAttrInfo *attributes = from && name ? mono_custom_attrs_from_assembly (from) : NULL;
    if (!attributes)
        return 0;
    int ignores = 0;
    for (int i = 0; i < attributes->num_attrs && !ignores; i++) {
        MonoCustomAttrEntry *entry = &attributes->attrs[i];
        if (!entry->ctor || !entry->data || entry->data_size < 4)
            continue;
        MonoClass *type = mono_method_get_class (entry->ctor);
        if (strcmp (mono_class_get_name (type), "IgnoresAccessChecksToAttribute") != 0 ||
            strcmp (mono_class_get_namespace (type), "System.Runtime.CompilerServices") != 0)
            continue;
        // The prolog 1, 0, then the string's length, where 0xFF stands for null.
        const char *data = (const char *)entry->data, *text;
        if (data[0] != 1 || data[1] != 0 || (uint8_t)data[2] == 0xFF)
            continue;
        uint8_t lead = (uint8_t)data[2];
        uint32_t encoded_size = (lead & 0x80) == 0 ? 1 : (lead & 0xC0) == 0x80 ? 2 : 4;
        if (entry->data_size < 2 + encoded_size)
            continue;
        uint32_t length = mono_metadata_decode_value (data + 2, &text);
        const char *end = data + entry->data_size;
        if (text < data || text > end)
            continue;
        ignores = length <= (size_t)(end - text) && names_assembly (text, length, name);
    }
    mono_custom_attrs_free (attributes);
    return ignores;
}

__attribute__((used)) mono_bool
sts2_can_access_method (MonoMethod *method, MonoMethod *called)
{
    return mono_method_can_access_method (method, called) ||
           ignores_access_checks_to (mono_method_get_class (method), mono_method_get_class (called));
}

__attribute__((used)) mono_bool
sts2_can_access_field (MonoMethod *method, MonoClassField *field)
{
    return mono_method_can_access_field (method, field) ||
           ignores_access_checks_to (mono_method_get_class (method), mono_field_get_parent (field));
}
