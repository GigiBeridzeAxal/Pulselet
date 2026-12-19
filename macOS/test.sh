#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p dist/mac
xcrun swiftc -parse-as-library -swift-version 5 macOS/Sources/{Quota,CLI,Hover}.swift macOS/Tests/Core.swift -o dist/mac/CoreChecks
python3 -c "import subprocess; subprocess.run(['dist/mac/CoreChecks'], timeout=45, check=True)"
