#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p dist/mac
xcrun swiftc -parse-as-library -swift-version 5 macOS/Sources/{Quota,CLI,Hover}.swift macOS/Tests/Core.swift -o dist/mac/CoreChecks
dist/mac/CoreChecks
