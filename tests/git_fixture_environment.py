"""Child environment for disposable Git fixtures in the Python test suite."""

import os


def git_fixture_environment(parent, hooks_directory):
    """Keep Git storage, hooks and Actions output under fixture control."""
    result = {k: v for k, v in parent.items()
              if not k.upper().startswith("GIT_") and k.upper() not in {"GITHUB_OUTPUT", "GITHUB_STEP_SUMMARY"}}
    result.update(GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull,
                  GIT_CONFIG_COUNT="1", GIT_CONFIG_KEY_0="core.hooksPath",
                  GIT_CONFIG_VALUE_0=str(hooks_directory))
    return result
