"""Execute the original Python methods with isolated launch callbacks."""
import ast
import json
import os
from pathlib import Path
import threading
import time
from types import SimpleNamespace


ROOT = Path(__file__).resolve().parents[4]


def original_method(relative, class_name, name, namespace):
    source = ROOT / relative
    tree = ast.parse(source.read_text(encoding="utf-8-sig"), filename=str(source))
    owner = next(node for node in tree.body if isinstance(node, ast.ClassDef) and node.name == class_name)
    method = next(node for node in owner.body if isinstance(node, ast.FunctionDef) and node.name == name)
    exec(compile(ast.Module(body=[method], type_ignores=[]), str(source), "exec"), namespace)
    return namespace[name]


class Scenario:
    def __init__(self, before_first, change):
        self._active_launch_targets = ["用户A", "用户B", "用户C"]
        self._launch_session_id = 1
        self._launch_cancel_event = threading.Event()
        self.is_launching = True
        self.APP_PATHS = [("isolated.exe", "")]
        self.launch_interval = 1
        self.launch_concurrency_limit = 1
        self.skip_running_sandbox_on_launch = False
        self.remember_volume = False
        self.sandbox_volume_memory = {}
        self.started = []
        self.completed = []
        self.before_first = before_first
        self.change = change
        self.changed = False

    def update(self):
        if self.changed:
            return
        self.changed = True
        assert self.started == ([] if self.before_first else ["用户A"]), self.started
        if self.change == "rename":
            assert self._rename_sandbox_refs_in_active_launch_by_display({"用户B": "用户B-新"})
        elif self.change == "delete":
            assert self._delete_sandbox_refs_in_active_launch_by_display(["用户B"])
        elif self.change == "all-delete":
            assert self._delete_sandbox_refs_in_active_launch_by_display(["用户A", "用户B", "用户C"])
        else:
            assert self._cancel_active_launch()

    def _log_operation_safe(self, message):
        if self.before_first and message.startswith("启动线程开始:"):
            self.update()

    def start_app_in_sandbox(self, name, path, directory):
        self.started.append(name)
        return True

    def _get_volume_memory_key(self, name):
        return name

    def _safe_call_after(self, callback, *args):
        callback(*args)

    def _set_launch_status_if_active(self, session, text):
        pass

    def _launch_done(self, *args):
        self.completed.append(args)


for name in ("_rename_sandbox_refs_in_active_launch_by_display",
             "_delete_sandbox_refs_in_active_launch_by_display",
             "_cancel_active_launch", "_is_launch_session_cancelled"):
    setattr(Scenario, name, original_method("shahe_bulk_launcher/features/lifecycle.py", "LifecycleMixin", name, {}))

results = []
for before_first in (True, False):
    for change in ("rename", "delete", "all-delete", "cancel"):
        scenario = Scenario(before_first, change)
        namespace = {"os": os, "threading": threading,
                     "time": SimpleNamespace(time=time.monotonic,
                                             sleep=lambda seconds: scenario.update() if not before_first else None)}
        launch = original_method("shahe_bulk_launcher/features/scheduling.py", "SchedulingMixin", "_launch_thread", namespace)
        launch(scenario, 1, scenario._active_launch_targets, time.monotonic())
        expected = (["用户A", "用户B-新", "用户C"] if change == "rename" else
                    ["用户A", "用户C"] if change == "delete" else
                    [] if before_first else ["用户A"])
        assert scenario.changed
        assert scenario.started == expected, (before_first, change, scenario.started, expected)
        assert len(scenario.completed) == 1
        assert scenario.completed[0][-1] == (change in ("all-delete", "cancel"))
        results.append(dict(beforeFirst=before_first, change=change, started=scenario.started))

print(json.dumps(dict(passed=len(results), failed=0, skipped=0, scenarios=results), ensure_ascii=False, indent=2))
