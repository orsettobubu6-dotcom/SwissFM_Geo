#!/usr/bin/env python3
"""Development probe, never gate evidence. Point 18.4 of tools/test_uso_v0436.py: «the page closes the
request and the listening stops at once». On the first Windows run the place was freed only after 30.0 s.
This probe repeats the same request against the real Collector and a real broker (amqtt), ends it in
several ways and measures how long the place («one listening at a time») stays taken:
  close      socket.close() right away, as the suite does
  fin        shutdown(SHUT_WR) only (a clean half close: FIN), socket kept open
  rst        SO_LINGER 0 + close (an abortive close: RST)
  aperta     nothing: the request is left open (control: the listening ends by itself after 30 s)
The place counts as free when a second «ascolta-tutto» is no longer refused with 409 within 1.5 s, so a
figure around 1.5 s means «at once». Only test data, a fresh work folder, port 18766.
Usage: sonda_18_4_annulla_ascolto.py <Sorgenti with a Release build> <empty work folder>
"""
import sys; sys.dont_write_bytecode = True
import asyncio, json, os, platform, shutil, socket, struct, subprocess, threading, time
from amqtt.broker import Broker
import paho.mqtt.client as mqtt
from http.client import HTTPConnection

ROOT, WORK = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
DLL = os.path.join(ROOT, "src", "SwissFm.Collector", "bin", "Release", "net10.0", "SwissFm.Raccoglitore.dll")
MQTT_PORT, HTTP_PORT, MUTA = 18885, 18766, 18888
HOSTP = "127.0.0.1:%d" % HTTP_PORT
BASE = "/pagina/configurazione"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(os.path.join(WORK, "data"))
ENV = dict(os.environ, RACCOGLITORE_CONFIG=os.path.join(WORK, "data", "sensori.json"), RACCOGLITORE_DB=os.path.join(WORK, "data", "sensori.sqlite"),
           RACCOGLITORE_SENZA_BROWSER="1", RACCOGLITORE_PORTA=str(HTTP_PORT), NO_PROXY="*", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
TOKEN = None


def http(method, path, body=None, timeout=60):
    h = {"Host": HOSTP}
    if method == "POST":
        h.update({"Origin": "http://" + HOSTP, "Sec-Fetch-Site": "same-origin", "Content-Type": "application/json", "X-Gettone": TOKEN})
    c = HTTPConnection("127.0.0.1", HTTP_PORT, timeout=timeout)
    try:
        c.request(method, path, body=json.dumps(body).encode() if body is not None else None, headers=h)
        r = c.getresponse(); b = r.read()
        try:
            return r.status, json.loads(b)
        except ValueError:
            return r.status, {}
    except Exception as e:
        return 0, {"errore": repr(e)}
    finally:
        c.close()


def wait(cond, secs):
    end = time.monotonic() + secs
    while time.monotonic() < end:
        try:
            if cond():
                return True
        except Exception:
            pass
        time.sleep(0.3)
    return False


def start_broker():
    ready = threading.Event()

    def run():
        loop = asyncio.new_event_loop(); asyncio.set_event_loop(loop)
        b = Broker({"listeners": {"default": {"type": "tcp", "bind": "127.0.0.1:%d" % MQTT_PORT}},
                    "plugins": {"amqtt.plugins.authentication.AnonymousAuthPlugin": {"allow_anonymous": True}}}, loop=loop)
        loop.run_until_complete(b.start()); ready.set(); loop.run_forever()
    threading.Thread(target=run, daemon=True).start()
    assert ready.wait(20), "the broker did not start"


def mute_server():
    srv = socket.socket(); srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); srv.bind(("127.0.0.1", MUTA)); srv.listen(5)
    held = []

    def serve():
        while True:
            try:
                c, _ = srv.accept(); held.append(c)   # accepted and never answered
            except OSError:
                return
    threading.Thread(target=serve, daemon=True).start()
    return srv


def publish_for(secs):
    def run():
        end = time.monotonic() + secs
        while time.monotonic() < end:
            try:
                p = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2); p.connect("127.0.0.1", MQTT_PORT); p.loop_start()
                p.publish("e/prova/num", "9", qos=1).wait_for_publish(10); p.loop_stop(); p.disconnect()
            except Exception:
                pass
            time.sleep(0.5)
    t = threading.Thread(target=run, daemon=True); t.start(); return t


def raw_request(path, body):
    sk = socket.create_connection(("127.0.0.1", HTTP_PORT))
    b = json.dumps(body).encode()
    head = ("POST %s%s HTTP/1.1\r\nHost: %s\r\nOrigin: http://%s\r\nSec-Fetch-Site: same-origin\r\nContent-Type: application/json\r\nX-Gettone: %s\r\nContent-Length: %d\r\n\r\n"
            % (BASE, path, HOSTP, HOSTP, TOKEN, len(b)))
    sk.sendall(head.encode() + b)
    return sk


def end_request(sk, how):
    if how == "close":
        sk.close()
    elif how == "fin":
        sk.shutdown(socket.SHUT_WR)
    elif how == "rst":
        sk.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("HH" if os.name == "nt" else "ii", 1, 0)); sk.close()
    # "aperta": nothing


def busy():
    """True while the place is taken: a second «ascolta-tutto» is refused at once with 409. If it is NOT refused it starts listening:
    it is then ended with an abortive close and the place is given time to come back."""
    sk = raw_request("/ascolta-tutto", {}); sk.settimeout(1.5)
    try:
        d = sk.recv(4096)
    except socket.timeout:
        d = b""
    except OSError:
        d = b""
    if b" 409 " in d.split(b"\r\n", 1)[0]:
        sk.close(); return True
    return sk   # it is listening now: the caller ends it


def free_the_place(limit=45):
    """Waits until «prova-indirizzo» (same place, answers as soon as a message arrives) gets through: the place is free and nothing is left listening."""
    t0 = time.monotonic()
    while time.monotonic() - t0 < limit:
        th = publish_for(3); s, _ = http("POST", BASE + "/prova-indirizzo", {"indirizzo": "e/prova/num", "valore": ""}, timeout=45); th.join()
        if s == 200:
            return True
        time.sleep(0.5)
    return False


def measure(path, body, how, settle=2.0, limit=40.0):
    """Starts the long request, checks that the place is taken, ends the request as asked and returns the seconds until the place is free."""
    sk = raw_request(path, body); time.sleep(settle)
    s, _ = http("POST", BASE + "/ascolta-tutto", {}, timeout=10)
    taken = s == 409
    t0 = time.monotonic(); end_request(sk, how)
    freed = None
    while time.monotonic() - t0 < limit:
        r = busy()
        if r is not True:
            freed = time.monotonic() - t0
            end_request(r, "rst")
            break
        time.sleep(0.25)
    try:
        sk.close()
    except OSError:
        pass
    return {"taken_while_open": taken, "freed_after_s": None if freed is None else round(freed, 2)}


def main():
    global TOKEN
    start_broker(); mute_server()
    log = open(os.path.join(WORK, "raccoglitore.log"), "ab")
    prog = subprocess.Popen(["dotnet", DLL], env=ENV, cwd=WORK, stdout=log, stderr=log, stdin=subprocess.DEVNULL)
    rows = []
    try:
        assert wait(lambda: http("GET", "/api/stato", timeout=5)[0] == 200, 60), "the Collector did not start"
        TOKEN = http("GET", BASE)[1]["gettone"]
        s, j = http("POST", BASE + "/punto", {"indirizzo": "localhost", "porta": MQTT_PORT, "utente": "", "password_azione": "mantieni", "tls": False})
        assert s == 200, ("the collection point was not saved", s, j)
        assert wait(lambda: http("GET", "/api/stato")[1]["collegamento"]["stato"] == "CONNECTED", 30), "the Collector did not connect to the broker"
        version = http("GET", "/api/stato")[1].get("versione")
        for name, path, body in (("ascolta-tutto", "/ascolta-tutto", {}),):
            for how in ("close", "fin", "rst", "close", "aperta"):
                assert free_the_place(), "the place did not come back before «%s %s»" % (name, how)
                time.sleep(1)
                r = measure(path, body, how)
                rows.append(dict(request=name, end=how, **r)); print(rows[-1], flush=True)
        report = {"kind": "development probe, not gate evidence", "point": "18.4", "platform": platform.platform(), "python": platform.python_version(),
                  "collector_version": version, "rows": rows}
        with open(os.path.join(WORK, "sonda_18_4.json"), "w", encoding="utf-8") as fh:
            json.dump(report, fh, ensure_ascii=False, indent=1)
        print(json.dumps(report, ensure_ascii=False))
    finally:
        prog.kill(); prog.wait(30); log.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
