#!/usr/bin/env bash
# The `check` check: the committed OpenAPI document (docs/openapi/moneta.json) is the one the controllers describe
# (IR-13). moneta-ui generates its API client from it and moneta-docs publishes it, so a controller change committed
# without `python3 scripts/openapi.py` fails here rather than reaching either. yggdrasil.yml runs it in the pinned .NET
# SDK image from the repository's root. No database and no port: the generator reflects over the controllers.
set -euo pipefail

# The repository's root, wherever this is run from.
cd "$(dirname "${BASH_SOURCE[0]}")/.."

export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# shellcheck source=ci/python.sh
. ci/python.sh
ensure_python3

# Builds the generator (and the Web API it references) in Release, regenerates into a temporary file and compares.
python3 scripts/openapi.py --check
