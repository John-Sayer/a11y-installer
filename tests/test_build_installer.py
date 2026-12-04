import hashlib
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import build_installer  # noqa: E402


class AppendPayloadTests(unittest.TestCase):
    def test_trailer_is_included_in_digest(self):
        with tempfile.TemporaryDirectory(prefix="a11y-installer-test-") as tmp:
            root = Path(tmp)
            setup = root / "setup.exe"
            payload = root / "payload.zip"
            output = root / "out.exe"
            setup.write_bytes(b"MZ" + b"\0" * 4096)
            payload.write_bytes(b"PK\x03\x04" + b"x" * 8192)

            digest, size = build_installer.append_payload(setup, payload, output)
            data = output.read_bytes()

            self.assertEqual(digest, hashlib.sha256(data).hexdigest())
            self.assertEqual(size, len(data))


if __name__ == "__main__":
    unittest.main()
