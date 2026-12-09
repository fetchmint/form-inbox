#!/usr/bin/env bash
# Asserts the built solution carries every code component with the version from its pcf manifest,
# referenced from customizations.xml and listed as a root component.
set -euo pipefail
zip=${1:-solution/bin/Release/FormInbox.zip}
[ -f "$zip" ] || { echo "no solution zip at $zip; build solution/FormInbox.cdsproj first"; exit 1; }
customizations=$(unzip -p "$zip" customizations.xml)
solution=$(unzip -p "$zip" solution.xml)
status=0
for manifest in pcf/*/ControlManifest.Input.xml; do
  control=$(basename "$(dirname "$manifest")")
  expected=$(grep -oP "constructor=\"$control\" version=\"\K[^\"]+" "$manifest")
  name="fmint_FormInbox.$control"
  actual=$(unzip -p "$zip" "Controls/$name/ControlManifest.xml" 2>/dev/null | grep -oP "constructor=\"$control\" version=\"\K[^\"]+" || true)
  unzip -l "$zip" "Controls/$name/bundle.js" >/dev/null 2>&1 || { echo "$name: bundle.js missing"; status=1; }
  grep -q "<Name>$name</Name>" <<<"$customizations" || { echo "$name: not in customizations.xml"; status=1; }
  grep -q "type=\"66\" schemaName=\"$name\"" <<<"$solution" || { echo "$name: not a root component"; status=1; }
  [ "$actual" = "$expected" ] || { echo "$name: version in zip '$actual', manifest says '$expected'"; status=1; }
  [ $status -eq 0 ] && echo "$name $actual OK"
done
exit $status
