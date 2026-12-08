#!/usr/bin/env bash
# Asserts the plug-in package carries the core engine and nothing from the Dataverse SDK.
set -euo pipefail
pkg=$(find plugin/bin/Release -maxdepth 1 -name '*.nupkg' | head -n 1)
[ -n "$pkg" ] || { echo "no plug-in package found; build plugin/ in Release first"; exit 1; }
contents=$(unzip -Z1 "$pkg")
for required in lib/net462/FormInbox.Plugins.dll lib/net462/FormInbox.Core.dll; do
  grep -qx "$required" <<<"$contents" || { echo "missing $required in $pkg"; exit 1; }
done
if grep -qiE 'Microsoft\.(Xrm|Crm)' <<<"$contents"; then
  echo "Dataverse SDK assemblies must not be packaged"; exit 1
fi
echo "plug-in package OK: $pkg"
