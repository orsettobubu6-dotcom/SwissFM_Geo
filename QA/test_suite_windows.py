#!/usr/bin/env python3
"""R0 REV11 · checks of QA/suite_windows.py that run on Linux: which suites a Windows run starts and which it lists as NON_APPLICABILE
(tools/suite_piattaforme.tsv), with a small model tree and with the real one. Nothing of the kit is started except in the model tree.
Usage: python3 -B QA/test_suite_windows.py
"""
import contextlib, io, os, pathlib, shutil, sys, tempfile, unittest
from unittest import mock

sys.dont_write_bytecode = True
QUI = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(QUI))
import suite_windows as sw  # noqa: E402

SORGENTI = QUI.parent / "Sorgenti"
BASELINE = 'PURE_SUITES="test_a test_b"\nSQL_SUITES="test_c"\nPYTHON_SUITES="test_d test_e"\n'
TSV = ("suite\tpiattaforme\tmotivo\n"
       "test_a\tlinux+windows\tok\n"
       "test_b\tlinux\tusa /proc\n"
       "test_c\tlinux+windows\tok\n"
       "test_d\tlinux\tusa bash\n"
       "test_e\tlinux+windows\tok\n")
CODICI = {"test_a": 0, "test_b": 1, "test_c": 2, "test_d": 1, "test_e": 1}   # the exit code of each model suite: the two marked «linux» would FAIL if started


class Modello(unittest.TestCase):
    def setUp(self):
        self.t = pathlib.Path(tempfile.mkdtemp(prefix="suite_windows_"))
        (self.t / "src" / "tools").mkdir(parents=True)
        (self.t / "src" / "tools" / "baseline_g00.sh").write_text(BASELINE, encoding="utf-8", newline="\n")
        (self.t / "src" / "tools" / "suite_piattaforme.tsv").write_text(TSV, encoding="utf-8", newline="\n")
        for nome, codice in CODICI.items():
            (self.t / "src" / "tools" / (nome + ".py")).write_text("import sys\nprint('eseguita %s')\nsys.exit(%d)\n" % (nome, codice), encoding="utf-8", newline="\n")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def corsa(self, piattaforma):
        out = self.t / ("out_" + piattaforma)
        testo = io.StringIO()
        ambiente = {k: v for k, v in os.environ.items() if k != "GITHUB_STEP_SUMMARY"}
        ambiente["GITHUB_STEP_SUMMARY"] = str(self.t / ("riassunto_%s.md" % piattaforma))
        with mock.patch.object(sys, "platform", piattaforma), mock.patch.object(sys, "argv", ["suite_windows.py", str(self.t / "src"), str(self.t / "src"), str(out)]), \
                mock.patch.dict(os.environ, ambiente, clear=True), contextlib.redirect_stdout(testo):
            rc = sw.main()
        esiti = [r.split("\t") for r in (out / "esiti.tsv").read_text(encoding="utf-8").split("\n") if r]
        return rc, testo.getvalue(), esiti, out, pathlib.Path(ambiente["GITHUB_STEP_SUMMARY"]).read_text(encoding="utf-8")

    def test_su_windows_una_suite_marcata_linux_non_parte_e_non_conta(self):
        rc, testo, esiti, out, riassunto = self.corsa("win32")
        self.assertEqual({"Puro test_a": "PASS", "Puro test_b": "NON_APPLICABILE", "SQL test_c": "NOT_RUN", "Python test_d": "NON_APPLICABILE", "Python test_e": "FAIL"}, {r[0]: r[1] for r in esiti})
        self.assertEqual(["Puro test_a", "Puro test_b", "SQL test_c", "Python test_d", "Python test_e"], [r[0] for r in esiti])
        self.assertIn("TOTALE SUITE: 1 PASS, 1 FAIL, 1 NOT_RUN, 2 NON_APPLICABILE", testo)
        self.assertEqual(1, rc)   # test_e fails for real: a FAIL is still a FAIL
        for nome in ("test_b", "test_d"):   # not started: no log, no work folder
            self.assertFalse((out / (nome + ".log")).exists(), nome)
            self.assertFalse((out / ("w_" + nome)).exists(), nome)
        self.assertIn("eseguita test_a", (out / "test_a.log").read_text(encoding="utf-8"))
        self.assertRegex(testo, r"NON_APPLICABILE Puro test_b +\| usa /proc")
        self.assertRegex(testo, r"NON_APPLICABILE Python test_d +\| usa bash")
        self.assertIn("| Puro test_b | usa /proc |", riassunto)
        self.assertIn("| Python test_d | NON_APPLICABILE | - | 0 |", riassunto)

    def test_senza_fail_veri_le_non_applicabili_non_fanno_fallire_la_corsa(self):
        (self.t / "src" / "tools" / "test_e.py").write_text("print('ok')\n", encoding="utf-8", newline="\n")
        rc, testo, _esiti, _out, _r = self.corsa("win32")
        self.assertIn("TOTALE SUITE: 2 PASS, 0 FAIL, 1 NOT_RUN, 2 NON_APPLICABILE", testo)
        self.assertEqual(0, rc)

    def test_su_linux_partono_tutte_come_prima(self):
        rc, testo, esiti, out, riassunto = self.corsa("linux")
        self.assertEqual(["PASS", "FAIL", "NOT_RUN", "FAIL", "FAIL"], [r[1] for r in esiti])
        self.assertEqual(["0", "1", "2", "1", "1"], [r[2] for r in esiti])
        self.assertIn("TOTALE SUITE: 1 PASS, 3 FAIL, 1 NOT_RUN, 0 NON_APPLICABILE", testo)
        self.assertEqual(1, rc)
        self.assertNotIn("NON_APPLICABILE ", testo)
        self.assertNotIn("non applicabile", riassunto)
        for nome in CODICI:
            self.assertTrue((out / (nome + ".log")).exists(), nome)

    def test_la_prova_della_piattaforma_non_avvia_nulla(self):
        testo = io.StringIO()
        with mock.patch.object(sys, "argv", ["suite_windows.py", str(self.t / "src"), "--prova-piattaforma", "win32"]), contextlib.redirect_stdout(testo):
            self.assertEqual(0, sw.main())
        righe = testo.getvalue().rstrip("\n").split("\n")
        self.assertEqual(["ESEGUE", "NON_APPLICABILE", "ESEGUE", "NON_APPLICABILE", "ESEGUE"], [r.split()[0] for r in righe[:-1]])
        self.assertEqual("PROVA PIATTAFORMA win32: 3 suite da eseguire, 2 NON_APPLICABILE (nessuna suite avviata)", righe[-1])
        self.assertEqual(["src"], sorted(p.name for p in self.t.iterdir()))   # nothing written
        testo = io.StringIO()
        with mock.patch.object(sys, "argv", ["suite_windows.py", str(self.t / "src"), "--prova-piattaforma", "linux"]), contextlib.redirect_stdout(testo):
            self.assertEqual(0, sw.main())
        self.assertTrue(testo.getvalue().endswith("PROVA PIATTAFORMA linux: 5 suite da eseguire, 0 NON_APPLICABILE (nessuna suite avviata)\n"))

    def test_una_piattaforma_non_ammessa_ferma_la_corsa_e_una_suite_non_elencata_parte(self):
        tsv = self.t / "src" / "tools" / "suite_piattaforme.tsv"
        tsv.write_text(TSV.replace("test_b\tlinux\t", "test_b\twindows\t"), encoding="utf-8", newline="\n")
        with self.assertRaises(SystemExit) as e:
            sw.platforms(self.t / "src")
        self.assertIn("riga 3", str(e.exception))
        tsv.write_text(TSV.replace("test_b\tlinux\tusa /proc\n", ""), encoding="utf-8", newline="\n")
        self.assertIsNone(sw.reason_not_applicable(sw.platforms(self.t / "src"), "test_b", "win32"))
        self.assertEqual("usa bash", sw.reason_not_applicable(sw.platforms(self.t / "src"), "test_d", "win32"))
        self.assertIsNone(sw.reason_not_applicable(sw.platforms(self.t / "src"), "test_d", "linux"))
        self.assertIsNone(sw.reason_not_applicable(sw.platforms(self.t / "src"), "test_d", "darwin"))


class AlberoVero(unittest.TestCase):
    def test_il_piano_per_windows_segue_il_file_delle_piattaforme(self):
        marche = sw.platforms(SORGENTI)
        piano = sw.read_plan(SORGENTI)
        self.assertEqual(sorted(marche), sorted(t for _l, t, _e in piano))   # every suite of the baseline has its mark, no mark without a suite
        fuori = [t for _l, t, _e in piano if sw.reason_not_applicable(marche, t, "win32")]
        self.assertEqual(sorted(t for t, (p, _m) in marche.items() if p == "linux"), sorted(fuori))
        self.assertEqual([], [t for _l, t, _e in piano if sw.reason_not_applicable(marche, t, "linux")])
        for nome in ("test_evidenze_v04432", "test_verifica_roadmap", "test_uso_v0436"):   # under analysis: they must keep running (and failing visibly) on Windows
            self.assertNotIn(nome, fuori)


if __name__ == "__main__":
    unittest.main(verbosity=1)
