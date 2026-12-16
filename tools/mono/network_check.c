// Linked into the Mono library by tools/mono/build_mono.py, which points .NET's calls of four libSystem.Native functions here:
// the AOT stubs in System.Net.NameResolution and System.Net.Sockets, and the P/Invoke table, which the interpreter and any
// DllImport of libSystem.Native go through. Every Dns call, HttpClient, ClientWebSocket and Socket reaches the system that way,
// whatever its proxy or handler settings. Code that makes system calls itself does not.
//
// A name is looked up only when the check the app installed allows it, and the addresses an allowed lookup returns are kept
// with that name. A connect, or a send that names an address, goes through to loopback, to a local socket, or to a kept address
// while the check still allows a name it was kept for, so an address the check stops allowing by name is closed too; any other
// address is put to the check, as text. Nothing is checked until the check is installed, which the app does before the
// game starts, so before any mod's code runs; the first install wins.
#include <arpa/inet.h>
#include <errno.h>
#include <netinet/in.h>
#include <pthread.h>
#include <stdint.h>
#include <string.h>
#include <sys/socket.h>

// As declared in src/native/libs/System.Native/pal_networking.h of the pinned runtime.
typedef struct {
    uint8_t Address[16];
    uint32_t IsIPv6;
    uint32_t ScopeId;
} IPAddress;
typedef struct {
    uint8_t *CanonicalName;
    uint8_t **Aliases;
    IPAddress *IPAddressList;
    int32_t IPAddressCount;
} HostEntry;
typedef struct {
    uint8_t *SocketAddress;
    void *IOVectors;
    uint8_t *ControlBuffer;
    int32_t SocketAddressLen;
    int32_t IOVectorCount;
    int32_t ControlBufferLen;
    int32_t Flags;
} MessageHeader;
enum { GETADDRINFO_NONAME = 5 }; // GetAddrInfoErrorFlags_EAI_NONAME: .NET says the host is not known

extern int32_t SystemNative_GetHostEntryForName (const uint8_t *address, int32_t addressFamily, HostEntry *entry);
extern int32_t SystemNative_Connect (intptr_t socket, uint8_t *socketAddress, int32_t socketAddressLen);
extern int32_t SystemNative_Connectx (intptr_t socket, uint8_t *socketAddress, int32_t socketAddressLen, uint8_t *data,
                                      int32_t dataLen, int32_t tfo, int *sent);
extern int32_t SystemNative_SendMessage (intptr_t socket, MessageHeader *messageHeader, int32_t flags, int64_t *sent);
extern int32_t SystemNative_ConvertErrorPlatformToPal (int32_t platformErrno);

typedef int32_t (*network_check) (const char *host);
static network_check installed;

// Addresses that allowed lookups returned, each with the name looked up, IPv4 ones mapped into IPv6, the oldest replaced
// first. A launch reaches a few dozen hosts, each with a handful of addresses. A DNS name is at most 253 characters.
#define KEPT_MAX 1024
#define KEPT_NAME_SIZE 256
#define KEPT_NAMES_ASKED 16
static struct {
    struct in6_addr address;
    char name[KEPT_NAME_SIZE];
} kept[KEPT_MAX];
static int kept_count, kept_next;
static pthread_mutex_t kept_lock = PTHREAD_MUTEX_INITIALIZER;

__attribute__((used)) int32_t
sts2_network_check_install (network_check check)
{
    network_check none = NULL;
    return check && __atomic_compare_exchange_n (&installed, &none, check, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE);
}

static void
mapped (const uint8_t *ipv4, struct in6_addr *address)
{
    memset (address, 0, sizeof *address);
    address->s6_addr[10] = address->s6_addr[11] = 0xFF;
    memcpy (&address->s6_addr[12], ipv4, 4);
}

// Copies the names an address was kept for into names, at most KEPT_NAMES_ASKED of them, and returns how many. The caller
// holds kept_lock.
static int
kept_names (const struct in6_addr *address, char names[][KEPT_NAME_SIZE])
{
    int found = 0;
    for (int i = 0; i < kept_count && found < KEPT_NAMES_ASKED; i++) {
        if (memcmp (&kept[i].address, address, sizeof *address) == 0)
            memcpy (names[found++], kept[i].name, KEPT_NAME_SIZE);
    }
    return found;
}

static void
keep (const char *name, const HostEntry *entry)
{
    // A longer name is no DNS name; its addresses are put to the check as text instead.
    if (strlen (name) >= KEPT_NAME_SIZE)
        return;
    pthread_mutex_lock (&kept_lock);
    for (int i = 0; i < entry->IPAddressCount; i++) {
        struct in6_addr address;
        if (entry->IPAddressList[i].IsIPv6)
            memcpy (&address, entry->IPAddressList[i].Address, sizeof address);
        else
            mapped (entry->IPAddressList[i].Address, &address);
        int known = 0;
        for (int k = 0; k < kept_count && !known; k++)
            known = memcmp (&kept[k].address, &address, sizeof address) == 0 && strcmp (kept[k].name, name) == 0;
        if (known)
            continue;
        kept[kept_next].address = address;
        strcpy (kept[kept_next].name, name);
        kept_next = (kept_next + 1) % KEPT_MAX;
        if (kept_count < KEPT_MAX)
            kept_count++;
    }
    pthread_mutex_unlock (&kept_lock);
}

// .NET passes the system's own sockaddr bytes.
static int
address_allowed (const uint8_t *socket_address, int32_t length)
{
    network_check check = __atomic_load_n (&installed, __ATOMIC_ACQUIRE);
    if (!check || !socket_address || length < (int32_t)sizeof (struct sockaddr))
        return 1;
    struct sockaddr_storage storage = { 0 };
    memcpy (&storage, socket_address, (size_t)length < sizeof storage ? (size_t)length : sizeof storage);
    struct in6_addr address;
    if (storage.ss_family == AF_INET && length >= (int32_t)sizeof (struct sockaddr_in))
        mapped ((const uint8_t *)&((struct sockaddr_in *)&storage)->sin_addr, &address);
    else if (storage.ss_family == AF_INET6 && length >= (int32_t)sizeof (struct sockaddr_in6))
        address = ((struct sockaddr_in6 *)&storage)->sin6_addr;
    else
        return storage.ss_family != AF_INET && storage.ss_family != AF_INET6; // a short one fails in the system call anyway
    int v4 = IN6_IS_ADDR_V4MAPPED (&address);
    if (v4 ? address.s6_addr[12] == 127 : IN6_IS_ADDR_LOOPBACK (&address))
        return 1;
    // The check is managed code, so it is asked once the lock is let go.
    char names[KEPT_NAMES_ASKED][KEPT_NAME_SIZE];
    pthread_mutex_lock (&kept_lock);
    int found = kept_names (&address, names);
    pthread_mutex_unlock (&kept_lock);
    for (int i = 0; i < found; i++) {
        if (check (names[i]))
            return 1;
    }
    char text[INET6_ADDRSTRLEN];
    if (!inet_ntop (v4 ? AF_INET : AF_INET6, v4 ? (const void *)&address.s6_addr[12] : (const void *)&address, text, sizeof text))
        return 0;
    return check (text) != 0;
}

__attribute__((used)) int32_t
sts2_get_host_entry_for_name (const uint8_t *address, int32_t addressFamily, HostEntry *entry)
{
    network_check check = __atomic_load_n (&installed, __ATOMIC_ACQUIRE);
    if (check && address && entry && !check ((const char *)address)) {
        memset (entry, 0, sizeof *entry);
        return GETADDRINFO_NONAME;
    }
    int32_t result = SystemNative_GetHostEntryForName (address, addressFamily, entry);
    if (check && address && result == 0)
        keep ((const char *)address, entry);
    return result;
}

__attribute__((used)) int32_t
sts2_connect (intptr_t socket, uint8_t *socketAddress, int32_t socketAddressLen)
{
    if (!address_allowed (socketAddress, socketAddressLen))
        return SystemNative_ConvertErrorPlatformToPal (ECONNREFUSED);
    return SystemNative_Connect (socket, socketAddress, socketAddressLen);
}

__attribute__((used)) int32_t
sts2_connectx (intptr_t socket, uint8_t *socketAddress, int32_t socketAddressLen, uint8_t *data, int32_t dataLen, int32_t tfo,
               int *sent)
{
    if (!address_allowed (socketAddress, socketAddressLen))
        return SystemNative_ConvertErrorPlatformToPal (ECONNREFUSED);
    return SystemNative_Connectx (socket, socketAddress, socketAddressLen, data, dataLen, tfo, sent);
}

__attribute__((used)) int32_t
sts2_send_message (intptr_t socket, MessageHeader *messageHeader, int32_t flags, int64_t *sent)
{
    if (messageHeader && !address_allowed (messageHeader->SocketAddress, messageHeader->SocketAddressLen))
        return SystemNative_ConvertErrorPlatformToPal (ECONNREFUSED);
    return SystemNative_SendMessage (socket, messageHeader, flags, sent);
}
