#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_FILE="$SCRIPT_DIR/WebDev.Tool.Tests.csproj"
RESULTS_DIR="$SCRIPT_DIR/TestResults"
REPORT_DIR="$RESULTS_DIR/CoverageReport"
FILTER="${1:-Category=Unit}"

# Ensure ~/.dotnet/tools is on PATH for global dotnet tools
export PATH="$PATH:$HOME/.dotnet/tools"

if ! command -v reportgenerator >/dev/null 2>&1; then
    echo "Installing dotnet-reportgenerator-globaltool..."
    dotnet tool install -g dotnet-reportgenerator-globaltool
fi

rm -rf "$RESULTS_DIR"

echo "Running tests with filter: $FILTER"
dotnet test "$PROJECT_FILE" \
    --filter "$FILTER" \
    --results-directory "$RESULTS_DIR" \
    --collect:"XPlat Code Coverage"

echo "Generating coverage report..."
reportgenerator \
    -reports:"$RESULTS_DIR/**/coverage.cobertura.xml" \
    -targetdir:"$REPORT_DIR" \
    -reporttypes:"Html;TextSummary"

echo ""
cat "$REPORT_DIR/Summary.txt"
echo ""
echo "HTML report: $REPORT_DIR/index.html"
