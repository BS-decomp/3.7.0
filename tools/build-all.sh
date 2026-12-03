#!/usr/bin/env bash
set -u

# Корень репозитория определяется по расположению скрипта:
# tools/build-all.sh -> на уровень выше.
ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
PROJECT="$ROOT/client"

export LD_LIBRARY_PATH=$HOME/unity-libs/usr/lib/x86_64-linux-gnu:${LD_LIBRARY_PATH:-}
export LD_PRELOAD=$HOME/bee-stdin-fix.so

UNITY=$HOME/unity/2021.3.45f2/Editor/Unity

run() {
    name=$1
    method=$2
    echo "=== $name start $(date +%H:%M:%S)"
    rm -f "$HOME/$name.log"
    xvfb-run -a -s "-screen 0 1280x720x24" "$UNITY" -batchmode -projectPath "$PROJECT" -executeMethod "$method" -logFile "$HOME/$name.log"
    code=$?
    echo "$code" > "$HOME/$name.exit"
    echo "=== $name exit=$code"
    if [ "$code" -ne 0 ]; then
        exit "$code"
    fi
}

echo "=== project: $PROJECT"
rm -f "$HOME/build-all.done"
run build-android BSBuild.BuildAndroid
run build-win-prep BSBuild.PrepareWindows
run build-windows BSBuild.BuildWindows64
run build-linux BSBuild.BuildLinux64
echo ALL_DONE > "$HOME/build-all.done"
echo "=== all done $(date +%H:%M:%S)"
