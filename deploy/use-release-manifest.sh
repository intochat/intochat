#!/bin/sh
# Writes the immutable image digests of a release-manifest.json (written by the release workflow) into the test
# stack config, so a rollout deploys exactly the images that release built. Test only: it refuses any other stack file.
#   sh deploy/use-release-manifest.sh release-manifest.json [deploy/Pulumi.test.yaml]
set -eu

manifest="${1:?usage: use-release-manifest.sh <release-manifest.json> [Pulumi.test.yaml]}"
stack="${2:-$(dirname "$0")/Pulumi.test.yaml}"

case "$(basename "$stack")" in
  Pulumi.test.yaml) ;;
  *) echo "Refusing $stack: only the test stack config (Pulumi.test.yaml) is rolled out." >&2; exit 1 ;;
esac

set_image() {
  key="$1"; field="$2"
  image=$(jq -er --arg f "$field" '.[$f] // empty' "$manifest") || { echo "$manifest has no $field." >&2; exit 1; }
  case "$image" in
    acrintochattest.azurecr.io/*@sha256:*) ;;
    *) echo "$field '$image' is not an acrintochattest.azurecr.io digest reference." >&2; exit 1 ;;
  esac
  grep -q "^  intochat-os:$key: " "$stack" || { echo "$stack has no intochat-os:$key." >&2; exit 1; }
  sed "s|^  intochat-os:$key: .*|  intochat-os:$key: \"$image\"|" "$stack" > "$stack.tmp" && mv "$stack.tmp" "$stack"
  echo "intochat-os:$key = $image"
}

set_image osImage osImage
set_image sandboxImage sandboxImage
set_image devSlotImage devSlotImage
