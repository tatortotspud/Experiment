#!/usr/bin/env bash
# Compiles the mod's game-free code with the simulator and runs every test. Needs mono (mcs + mono).
cd "$(dirname "$0")" || exit 1
command -v mcs >/dev/null 2>&1 || { echo "mcs (mono) isn't installed: can't run the tests."; exit 1; }
out="$(mktemp -d)"
src=(Sim/*.cs ../DVAutoPilot/*.cs)
mcs -langversion:latest -nowarn:649,169,414,219 -target:library -out:"$out/core.dll" "${src[@]}" > "$out/build.txt" 2>&1 || { echo "BUILD FAILED"; grep error "$out/build.txt" | head; exit 1; }
fails=0
for f in Test*.cs; do
    t="T${f#Test}"; t="${t%.cs}"
    mcs -langversion:latest -nowarn:649,169,414,219 -r:"$out/core.dll" -out:"$out/$t.exe" "$f" > "$out/$t.build" 2>&1 || { echo "$t: BUILD FAILED"; grep error "$out/$t.build" | head -5; fails=$((fails+1)); continue; }
    (cd "$out" && timeout 300 mono "$t.exe") > "$out/$t.txt" 2>&1
    if grep -q "^FAIL" "$out/$t.txt" || ! grep -q "^ok" "$out/$t.txt"; then echo "$t:"; grep -v "^ok" "$out/$t.txt" | head -20; fails=$((fails+1)); else echo "$t: ok ($(grep -c '^ok' "$out/$t.txt") checks)"; fi
done
rm -rf "$out"
echo; [ $fails -eq 0 ] && echo "All tests passed." || echo "$fails test(s) failed."
exit $fails
