"""Exercise which lookups and connections the network check lets through, with libSystem.Native stubbed, on the Mac."""
import pathlib
import shutil
import subprocess
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
REFUSED_NAME = 5
REFUSED_ADDRESS = 1000 + 61  # the stub's conversion of ECONNREFUSED


class NetworkCheckTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temporary = tempfile.TemporaryDirectory()
        folder = pathlib.Path(cls.temporary.name)
        source = folder / "check.c"
        source.write_text('''
            #include "network_check.c"
            #include <stdio.h>
            #include <stdlib.h>
            #include <sys/un.h>

            // Names the stub resolves: "steam.test" and "mirror.test" to the same addresses, and any other to "other".
            static IPAddress steam[] = { { { 10, 0, 0, 1 }, 0, 0 }, { { 0x20, 0x01, 0x0d, 0xb8, [15] = 1 }, 1, 0 } };
            static IPAddress other[] = { { { 10, 0, 0, 2 }, 0, 0 } };
            static char *allowed_name = "";

            int32_t SystemNative_GetHostEntryForName (const uint8_t *address, int32_t family, HostEntry *entry) {
                (void)family;
                printf ("system lookup %s\\n", address);
                int is_steam = strcmp ((const char *)address, "steam.test") == 0 || strcmp ((const char *)address, "mirror.test") == 0;
                entry->IPAddressList = is_steam ? steam : other;
                entry->IPAddressCount = is_steam ? 2 : 1;
                return 0;
            }
            int32_t SystemNative_Connect (intptr_t s, uint8_t *a, int32_t l) { (void)s; (void)a; (void)l; return 0; }
            int32_t SystemNative_Connectx (intptr_t s, uint8_t *a, int32_t l, uint8_t *d, int32_t dl, int32_t t, int *sent) {
                (void)s; (void)a; (void)l; (void)d; (void)dl; (void)t; (void)sent; return 0;
            }
            int32_t SystemNative_SendMessage (intptr_t s, MessageHeader *h, int32_t f, int64_t *sent) { (void)s; (void)h; (void)f; (void)sent; return 0; }
            int32_t SystemNative_ConvertErrorPlatformToPal (int32_t error) { return 1000 + error; }

            // Allows the names in allowed_name, separated by commas.
            static int32_t check (const char *host) {
                printf ("asked %s\\n", host);
                size_t length = strlen (host);
                for (const char *at = allowed_name;;) {
                    const char *end = strchr (at, ',');
                    size_t part = end ? (size_t)(end - at) : strlen (at);
                    if (part == length && strncmp (at, host, length) == 0)
                        return 1;
                    if (!end)
                        return 0;
                    at = end + 1;
                }
            }
            static int32_t allow_everything (const char *host) { (void)host; return 1; }

            // An address as the system's sockaddr; "mapped:" puts an IPv4 address in an IPv6 one, as a dual-mode socket does.
            static int32_t with_address (const char *text, int32_t (*call) (uint8_t *, int32_t)) {
                struct sockaddr_storage storage = { 0 };
                struct sockaddr_in *v4 = (struct sockaddr_in *)&storage;
                struct sockaddr_in6 *v6 = (struct sockaddr_in6 *)&storage;
                if (strncmp (text, "mapped:", 7) == 0) {
                    v6->sin6_family = AF_INET6;
                    uint8_t bytes[4];
                    inet_pton (AF_INET, text + 7, bytes);
                    mapped (bytes, &v6->sin6_addr);
                    return call ((uint8_t *)&storage, sizeof *v6);
                }
                if (inet_pton (AF_INET, text, &v4->sin_addr) == 1) {
                    v4->sin_family = AF_INET;
                    return call ((uint8_t *)&storage, sizeof *v4);
                }
                v6->sin6_family = AF_INET6;
                inet_pton (AF_INET6, text, &v6->sin6_addr);
                return call ((uint8_t *)&storage, sizeof *v6);
            }
            static int32_t connect_to (uint8_t *a, int32_t l) { return sts2_connect (3, a, l); }
            static int32_t connectx_to (uint8_t *a, int32_t l) { int sent; return sts2_connectx (3, a, l, NULL, 0, 0, &sent); }
            static int32_t send_to (uint8_t *a, int32_t l) {
                MessageHeader header = { a, NULL, NULL, l, 0, 0, 0 };
                int64_t sent;
                return sts2_send_message (3, &header, 0, &sent);
            }

            // check <command> ...: install <allowed names>, allow <allowed names> (what the installed check allows from then on),
            // install-all, lookup <name>, connect, connectx and send <address>, send-connected, local; prints each outcome.
            int main (int argc, char **argv) {
                for (int i = 1; i < argc; i++) {
                    const char *command = argv[i];
                    if (!strcmp (command, "install")) {
                        allowed_name = argv[++i];
                        printf ("install %d\\n", sts2_network_check_install (check));
                    } else if (!strcmp (command, "allow")) {
                        allowed_name = argv[++i];
                    } else if (!strcmp (command, "install-all")) {
                        printf ("install %d\\n", sts2_network_check_install (allow_everything));
                    } else if (!strcmp (command, "lookup")) {
                        HostEntry entry = { 0 };
                        const char *name = argv[++i];
                        printf ("lookup %s %d\\n", name, sts2_get_host_entry_for_name ((const uint8_t *)name, 0, &entry));
                    } else if (!strcmp (command, "connect")) {
                        printf ("connect %s %d\\n", argv[i + 1], with_address (argv[i + 1], connect_to));
                        i++;
                    } else if (!strcmp (command, "connectx")) {
                        printf ("connectx %s %d\\n", argv[i + 1], with_address (argv[i + 1], connectx_to));
                        i++;
                    } else if (!strcmp (command, "send")) {
                        printf ("send %s %d\\n", argv[i + 1], with_address (argv[i + 1], send_to));
                        i++;
                    } else if (!strcmp (command, "send-connected")) {
                        printf ("send-connected %d\\n", send_to (NULL, 0));
                    } else if (!strcmp (command, "local")) {
                        struct sockaddr_un local = { 0 };
                        local.sun_family = AF_UNIX;
                        strcpy (local.sun_path, "/tmp/socket");
                        printf ("local %d\\n", sts2_connect (3, (uint8_t *)&local, sizeof local));
                    }
                }
                return 0;
            }
        ''')
        cls.executable = folder / "check"
        compiler = shutil.which("clang")
        if not compiler:
            raise unittest.SkipTest("clang is needed for the network check")
        subprocess.run([compiler, "-I", str(ROOT / "tools/mono"), str(source), "-o", str(cls.executable)], check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        cls.temporary.cleanup()

    def run_check(self, *arguments):
        return subprocess.run([str(self.executable), *arguments], capture_output=True, text=True, check=True).stdout.splitlines()

    def test_nothing_is_checked_before_the_check_is_installed(self):
        self.assertEqual(self.run_check("lookup", "other.test", "connect", "192.0.2.7"),
                         ["system lookup other.test", "lookup other.test 0", "connect 192.0.2.7 0"])

    def test_a_name_the_check_refuses_is_not_looked_up(self):
        self.assertEqual(self.run_check("install", "steam.test", "lookup", "other.test"),
                         ["install 1", "asked other.test", f"lookup other.test {REFUSED_NAME}"])

    def test_an_allowed_name_is_looked_up_and_its_addresses_connect(self):
        lines = self.run_check("install", "steam.test", "lookup", "steam.test", "connect", "10.0.0.1", "connect", "2001:db8::1",
                               "connectx", "10.0.0.1", "connect", "mapped:10.0.0.1", "send", "10.0.0.1")
        self.assertEqual(lines, ["install 1", "asked steam.test", "system lookup steam.test", "lookup steam.test 0",
                                 "asked steam.test", "connect 10.0.0.1 0", "asked steam.test", "connect 2001:db8::1 0",
                                 "asked steam.test", "connectx 10.0.0.1 0", "asked steam.test", "connect mapped:10.0.0.1 0",
                                 "asked steam.test", "send 10.0.0.1 0"])

    def test_the_addresses_of_a_name_the_check_stops_allowing_are_refused(self):
        lines = self.run_check("install", "steam.test", "lookup", "steam.test", "allow", "", "connect", "10.0.0.1",
                               "send", "2001:db8::1")
        self.assertEqual(lines[4:], ["asked steam.test", "asked 10.0.0.1", f"connect 10.0.0.1 {REFUSED_ADDRESS}",
                                     "asked steam.test", "asked 2001:db8::1", f"send 2001:db8::1 {REFUSED_ADDRESS}"])

    def test_an_address_stays_open_while_another_name_it_was_kept_for_is_allowed(self):
        lines = self.run_check("install", "steam.test,mirror.test", "lookup", "steam.test", "lookup", "mirror.test",
                               "allow", "mirror.test", "connect", "10.0.0.1")
        self.assertEqual(lines[-3:], ["asked steam.test", "asked mirror.test", "connect 10.0.0.1 0"])

    def test_an_address_no_allowed_name_gave_is_put_to_the_check_and_refused(self):
        lines = self.run_check("install", "steam.test", "lookup", "steam.test", "connect", "10.0.0.2", "connectx", "2001:db8::2",
                               "send", "mapped:10.0.0.9")
        self.assertEqual(lines[4:], ["asked 10.0.0.2", f"connect 10.0.0.2 {REFUSED_ADDRESS}",
                                     "asked 2001:db8::2", f"connectx 2001:db8::2 {REFUSED_ADDRESS}",
                                     "asked 10.0.0.9", f"send mapped:10.0.0.9 {REFUSED_ADDRESS}"])

    def test_the_addresses_of_a_refused_name_stay_refused(self):
        lines = self.run_check("install", "steam.test", "lookup", "other.test", "connect", "10.0.0.2")
        self.assertEqual(lines[-1], f"connect 10.0.0.2 {REFUSED_ADDRESS}")

    def test_the_check_decides_an_address_it_is_asked_about(self):
        self.assertEqual(self.run_check("install", "192.0.2.7", "connect", "192.0.2.7"),
                         ["install 1", "asked 192.0.2.7", "connect 192.0.2.7 0"])

    def test_loopback_a_local_socket_and_a_connected_send_need_no_check(self):
        self.assertEqual(self.run_check("install", "steam.test", "connect", "127.0.0.1", "connect", "::1", "connect", "mapped:127.0.0.5",
                                        "send-connected", "local"),
                         ["install 1", "connect 127.0.0.1 0", "connect ::1 0", "connect mapped:127.0.0.5 0", "send-connected 0", "local 0"])

    def test_the_first_install_wins(self):
        self.assertEqual(self.run_check("install", "steam.test", "install-all", "lookup", "other.test"),
                         ["install 1", "install 0", "asked other.test", f"lookup other.test {REFUSED_NAME}"])


if __name__ == "__main__":
    unittest.main()
