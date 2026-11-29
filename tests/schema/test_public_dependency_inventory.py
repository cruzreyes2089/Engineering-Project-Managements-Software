import copy
import importlib.util
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("public_dependencies", ROOT / "tools/release/inventory_public_dependencies.py")
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)

class PublicDependencyInventoryTests(unittest.TestCase):
    def setUp(self):
        self.target = ".NETCoreApp,Version=v10.0/win-x64"
        entries = {n + "/0.4.12": {"type": "project"} for n in m.PROJECTS}
        entries.update({"Microsoft.Data.Sqlite/10.0.15": {"type": "package"},
                        "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.15": {"type": "runtimepack"}})
        self.data = {"runtimeTarget": {"name": self.target},
                     "libraries": entries, "targets": {self.target: {k: {} for k in entries}}}
    def report(self):
        return m.inventory(json.dumps(self.data).encode())
    def test_inventory_never_approves_distribution(self):
        report = self.report()
        self.assertEqual(report["componentCount"], 5)
        self.assertFalse(report["licenseReviewComplete"])
        self.assertFalse(report["physicalPayloadCoverageProven"])
        self.assertFalse(report["releaseAuthorized"])
    def test_unmapped_target_and_case_alias(self):
        self.data["targets"][self.target]["Unknown/1.0"] = {}
        with self.assertRaises(ValueError):
            self.report()
        del self.data["targets"][self.target]["Unknown/1.0"]
        self.data["libraries"]["microsoft.data.sqlite/10.0.15"] = {"type": "package"}
        with self.assertRaises(ValueError):
            self.report()
    def test_unreviewed_project_and_wrong_architecture(self):
        self.data["libraries"]["Unreviewed/1.0"] = {"type": "project"}
        with self.assertRaises(ValueError):
            self.report()
        del self.data["libraries"]["Unreviewed/1.0"]
        self.data["runtimeTarget"]["name"] = ".NETCoreApp,Version=v10.0/win-arm64"
        with self.assertRaises(ValueError):
            self.report()
    def test_duplicate_keys(self):
        with self.assertRaises(ValueError):
            m.inventory(b'{"libraries":{},"libraries":{}}')
