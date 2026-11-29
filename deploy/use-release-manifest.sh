#!/bin/sh
# Writes the immutable image digests of a release-manifest.json (written by the release workflow) into the test
# stack config. Run it by hand; no workflow runs it, and nothing deploys from deploy/ (see README.md).
# Test only: it refuses any stack file other than Pulumi.test.yaml.
#   sh deploy/use-release-manifest.sh release-manifest.json [deploy/Pulumi.test.yaml]
# Every value must be acrintochattest.azurecr.io/<the key's repository>@sha256:<64 lowercase hex>. All three are
# checked before the file is written, so a rejected manifest leaves the stack config unchanged.
set -eu

manifest="${1:?usage: use-release-manifest.sh <release-manifest.json> [Pulumi.test.yaml]}"
stack="${2:-$(dirname "$0")/Pulumi.test.yaml}"

case "$(basename "$stack")" in
  Pulumi.test.yaml) ;;
  *) echo "Refusing $stack: only the test stack config (Pulumi.test.yaml) is rolled out." >&2; exit 1 ;;
esac

# Reads one manifest field and accepts it only as a digest reference of the expected repository.
digest() {
  field="$1"; repository="$2"
  value=$(jq -ej --arg f "$field" '.[$f] | strings' "$manifest") || { echo "$manifest has no string $field." >&2; exit 1; }
  if [ "$(printf '%s' "$value" | wc -l)" -ne 0 ]; then echo "$field spans more than one line." >&2; exit 1; fi
  if ! printf '%s' "$value" | grep -Eqx "acrintochattest\.azurecr\.io/${repository}@sha256:[0-9a-f]{64}"; then
    echo "$field is not acrintochattest.azurecr.io/${repository}@sha256:<64 lowercase hex>." >&2
    exit 1
  fi
  printf '%s' "$value"
}

OS_IMAGE=$(digest osImage os)
SANDBOX_IMAGE=$(digest sandboxImage sandbox)
DEVSLOT_IMAGE=$(digest devSlotImage devslot)

for key in osImage sandboxImage devSlotImage; do
  grep -q "^  intochat-os:$key: " "$stack" || { echo "$stack has no intochat-os:$key." >&2; exit 1; }
done

# awk takes the values from the environment, so no character in them is interpreted.
OS_IMAGE="$OS_IMAGE" SANDBOX_IMAGE="$SANDBOX_IMAGE" DEVSLOT_IMAGE="$DEVSLOT_IMAGE" awk '
  /^  intochat-os:osImage: /      { print "  intochat-os:osImage: \"" ENVIRON["OS_IMAGE"] "\""; next }
  /^  intochat-os:sandboxImage: / { print "  intochat-os:sandboxImage: \"" ENVIRON["SANDBOX_IMAGE"] "\""; next }
  /^  intochat-os:devSlotImage: / { print "  intochat-os:devSlotImage: \"" ENVIRON["DEVSLOT_IMAGE"] "\""; next }
  { print }
' "$stack" > "$stack.tmp"
mv "$stack.tmp" "$stack"
echo "intochat-os:osImage = $OS_IMAGE"
echo "intochat-os:sandboxImage = $SANDBOX_IMAGE"
echo "intochat-os:devSlotImage = $DEVSLOT_IMAGE"
