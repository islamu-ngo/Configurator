#!/usr/bin/env bash
# One-time transition of the reviewed pre-release catalog, not an input format for the Store.
set -euo pipefail

[[ $# == 2 && -d $1 && ! -e $2 ]] || exit 64
old=$1
new=$2
expected=65fa523a94197517935f80bdb4ebcdf663013dab14de95b8c05ea38687248400
read -r digest _ < <(sha256sum "$old/index.json")
[[ $digest == "$expected" ]] || { echo "unexpected-transition-baseline" >&2; exit 1; }

# Only Event's unreleased editing history was withdrawn. The other two payloads
# must be the exact original canonical bytes, including their packed identities.
mkdir "$new"
for slug in grafana-oss minimal-self-hosted; do
  IFS=$'\t' read -r origin version pin < <(
    jq -er --arg slug "$slug" '
      .projects[] | select(.projectId == $slug) | .revisions | select(length == 1) |
      .[0] | [.snapshotPath, .applicationVersions[0], .digest] | @tsv
    ' "$old/index.json"
  )
  read -r actual _ < <(sha256sum "$old/$origin")
  [[ $actual == "$pin" ]] || { echo "transition-payload-mismatch" >&2; exit 1; }
  mkdir -p "$new/definitions/$slug"
  cp -- "$old/$origin" "$new/definitions/$slug/$slug-$version.json"
done
jq '
  .projects |= map(select(.projectId != "islamu-event") |
    .projectId as $slug | .revisions |= map(
      .applicationVersions[0] as $v | . + {
        softwareVersion: $v, development: false, compatibleVersions: .applicationVersions,
        snapshotPath: ("definitions/" + $slug + "/" + $slug + "-" + $v + ".json")
      }))
' "$old/index.json" > "$new/index.json"
