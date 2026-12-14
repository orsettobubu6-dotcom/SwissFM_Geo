"""Supporto QA su Linux. Nessuna scrittura sul sistema di produzione."""
import sys
sys.dont_write_bytecode = True
import ipaddress
import os
from pathlib import Path


def remote_v4(peer):
    """Decodifica le parole native di tcp e tcp6. IPv6 nativo resta distinto."""
    address, port = peer.split(":")
    if len(address) not in (8, 32) or len(port) != 4:
        raise ValueError("Formato endpoint /proc inatteso")
    raw = b"".join(int(address[i:i+8], 16).to_bytes(4, sys.byteorder)
                   for i in range(0, len(address), 8))
    ip = ipaddress.ip_address(raw)
    if ip.version == 6:
        ip = ip.ipv4_mapped
    return None if ip is None else f"{ip}:{int(port, 16)}"


def established_ipv4(pid):
    inodes = set()
    for fd in Path(f"/proc/{pid}/fd").iterdir():
        try:
            link = os.readlink(fd)
        except FileNotFoundError:
            continue
        if link.startswith("socket:[") and link.endswith("]"):
            inodes.add(link[8:-1])
    peers = []
    for name in ("tcp", "tcp6"):
        table = Path(f"/proc/{pid}/net/{name}")
        if name == "tcp6" and not table.exists():
            continue
        for row in table.read_text().splitlines()[1:]:
            fields = row.split()
            if len(fields) > 9 and fields[3] == "01" and fields[9] in inodes:
                endpoint = remote_v4(fields[2])
                if endpoint is not None:
                    peers.append(endpoint)
    return peers


def qa_volume(label, kib, readonly=False):
    """Le prove di copia esigono un tmpfs dedicato, vuoto e della capacità esatta."""
    name = {"ro":"/qa_ro", "pieno":"/qa_full", "pieno2":"/qa_restore", "sqlite":"/qa_db"}[label]
    path = Path(name)
    matches = [line for line in Path("/proc/self/mountinfo").read_text().splitlines()
               if line.split()[4] == name]
    if len(matches) != 1 or matches[0].split(" - ")[1].split()[0] != "tmpfs":
        raise RuntimeError(f"{name} richiede un mount tmpfs dedicato")
    fs = os.statvfs(path)
    if (path.resolve() != path or not os.path.ismount(path) or any(path.iterdir())
            or fs.f_blocks * fs.f_frsize != kib * 1024 or fs.f_bavail != fs.f_blocks
            or bool(fs.f_flag & os.ST_RDONLY) != readonly):
        raise RuntimeError(f"{name} non conforme, richiesti {kib} KiB vuoti, ro={readonly}")
    print(f"QA tmpfs verificato {path} {kib} KiB ro={readonly}", flush=True)
    return str(path)
