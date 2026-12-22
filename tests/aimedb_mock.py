"""Local stand-in for an AimeDB (port 22345 protocol), answering like ARTEMiS core/aimedb.py for the requests the
AME kernel sends: lookup_ex 0x0F, register 0x05, felica_lookup_ex 0x11. Unknown cards are unregistered (-1); a
FeliCa card's access code is its IDm in decimal, as ARTEMiS derives it. Usage: aimedb_mock.py PORTFILE LOGFILE."""
import socket, struct, sys, threading
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes

KEY = b"Copyright(C)SEGA"
registered = {}            # luid hex -> aime id
log = open(sys.argv[2], "a", encoding="utf-8", buffering=1)


def crypt(data, enc):
    c = Cipher(algorithms.AES(KEY), modes.ECB())
    op = c.encryptor() if enc else c.decryptor()
    return op.update(data) + op.finalize()


def recv_all(conn, n):
    buf = b""
    while len(buf) < n:
        part = conn.recv(n - len(buf))
        if not part:
            raise EOFError
        buf += part
    return buf


def reply(cmd, length, body):
    pkt = bytearray(length)
    struct.pack_into("<HHHHH", pkt, 0, 0xA13E, 0x3087, cmd, length, 1)
    pkt[0x20:0x20 + len(body)] = body
    return crypt(bytes(pkt), True)


def handle(conn):
    with conn:
        head = recv_all(conn, 16)
        length = struct.unpack_from("<H", crypt(head, False), 6)[0]
        data = crypt(head + recv_all(conn, length - 16), False)
        cmd = struct.unpack_from("<H", data, 4)[0]
        if cmd == 0x11:
            idm, pmm = struct.unpack_from(">QQ", data, 0x30)
            ac = str(idm).zfill(20)
            uid = registered.get(ac, -1)
            log.write(f"felica_lookup_ex len={length:#x} idm={idm:016X} pmm={pmm:016X}\n")
            body = struct.pack("<iii", uid, -1, -1) + bytes.fromhex(ac)
            conn.sendall(reply(0x12, 0x130, body))
        elif cmd == 0x0F:
            luid = data[0x20:0x2A].hex()
            log.write(f"lookup_ex known={luid in registered}\n")
            conn.sendall(reply(0x10, 0x130, struct.pack("<i", registered.get(luid, -1))))
        elif cmd == 0x05:
            luid = data[0x20:0x2A].hex()
            registered[luid] = 7777
            log.write("register\n")
            conn.sendall(reply(0x06, 0x30, struct.pack("<i", 7777)))
        else:
            log.write(f"unknown cmd {cmd:#x}\n")


srv = socket.socket()
srv.bind(("127.0.0.1", 0))
srv.listen(8)
open(sys.argv[1], "w").write(str(srv.getsockname()[1]))
while True:
    c, _ = srv.accept()
    threading.Thread(target=handle, args=(c,), daemon=True).start()
