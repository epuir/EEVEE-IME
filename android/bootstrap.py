"""Run one UTF-8 program in an isolated one-shot process."""
import sys
from importlib.machinery import ExtensionFileLoader, ModuleSpec


class NativeModules:
    @staticmethod
    def find_spec(name, path=None, target=None):
        if not name.isidentifier():
            return None
        filename = sys._libdir + "/libpy_" + name + ".so"
        try:
            import posix
            posix.stat(filename)
        except OSError:
            return None
        return ModuleSpec(name, ExtensionFileLoader(name, filename), origin=filename)


sys.meta_path.append(NativeModules())
import io
import traceback


class Output(io.StringIO):
    def write(self, text):
        if self.tell() + len(text) > 32768:
            super().write(text[:max(0, 32768 - self.tell())])
            raise OverflowError("输出超过 32768 字符")
        return super().write(text)


def run(source, stdin):
    sys.stdin = io.StringIO(stdin)
    sys.stdout = sys.stderr = output = Output()
    status = 0
    try:
        exec(compile(source, "<伊布>", "exec"), {"__name__": "__main__"})
    except SystemExit as error:
        status = error.code if isinstance(error.code, int) else int(error.code is not None)
        if status and not isinstance(error.code, int):
            print(error.code)
    except BaseException:
        status = 1
        try:
            traceback.print_exc(limit=-8)
        except OverflowError:
            pass
    text = output.getvalue()
    if len(text) >= 32768:
        text += "\n… 输出已截断"
    return (str(status) + "\n" + text).encode("utf-8", "replace")
