"""Test environment setup.

`app.config` reads settings at import and exits when a required variable is
missing. That is deliberate for the running service, but it means importing the
module under test needs the environment populated first. conftest runs before
test modules are imported, so this is the place to do it.

These values are never connected to. Tests that need a real database open one
explicitly.
"""

import os

os.environ.setdefault("ENV", "local")
os.environ.setdefault("DATABASE_URL", "postgresql+asyncpg://user:pass@localhost:5432/test")
