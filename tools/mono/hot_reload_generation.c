// Linked into the Mono library by tools/mono/build_mono.py, then mono_library.patch_hot_reload_generation points the
// pthread_getspecific calls with which Mono's hot reload component reads a thread's generation here.
//
// Mods patch the game with hot reload updates. Mono 10.0.12 raises the generation
// of updates a thread may see only on the thread that applies an update. Once an assembly has been updated, a read of its
// metadata on any other thread looks for a delta at or below that thread's generation, finds none, and fails an assertion
// (hot_reload.c, effective_table_mutant). Every thread sees the latest published
// update instead, and the thread applying one keeps the generation it is applying.
#include <pthread.h>
#include <stdint.h>

extern uint32_t mono_metadata_update_thread_expose_published (void);

__attribute__((used)) void *
sts2_hot_reload_generation (pthread_key_t key)
{
    uintptr_t own = (uintptr_t)pthread_getspecific (key);
    uintptr_t published = mono_metadata_update_thread_expose_published (); // sets this thread's generation to it
    if (own <= published)
        return (void *)published;
    pthread_setspecific (key, (void *)own);
    return (void *)own;
}
