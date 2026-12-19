#!/bin/bash
set -euo pipefail

cupsd -f &
cups_pid=$!
app_pid=
cleanup() {
    kill "$cups_pid" 2>/dev/null || true
    if [[ -n "$app_pid" ]]; then
        kill "$app_pid" 2>/dev/null || true
    fi
    wait || true
}
trap cleanup EXIT
trap 'exit 143' TERM
trap 'exit 130' INT

for attempt in {1..30}; do
    if lpstat -r >/dev/null 2>&1; then
        break
    fi
    if ! kill -0 "$cups_pid" 2>/dev/null || [[ "$attempt" -eq 30 ]]; then
        echo "CUPS failed to start" >&2
        exit 1
    fi
    sleep 1
done

gosu app dotnet PrintIt.WebHost.dll &
app_pid=$!
set +e
wait -n "$cups_pid" "$app_pid"
status=$?
set -e
if ! kill -0 "$cups_pid" 2>/dev/null; then
    echo "CUPS stopped unexpectedly" >&2
    exit 1
fi
exit "$status"
