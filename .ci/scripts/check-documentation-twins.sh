#!/usr/bin/env bash
set -euo pipefail

policy=.ci/policy/documentation-twins.tsv

die() {
  printf 'Documentation parity: %s\n' "$*" >&2
  exit 2
}

verify_commit() {
  [[ $2 =~ ^[0-9a-f]{40}$ ]] || die "$1 is not a full SHA-1 object ID."
  [[ $(git --no-replace-objects cat-file -t "$2") == commit ]] ||
    die "$1 is not an available commit."
}

check_parity() {
  local metadata path new_mode old_blob new_blob artifact guide anchor row
  local name='[A-Za-z0-9._/-]+'
  local row_pattern="^($name)"$'\t'"(docs/public/$name[.]md)"$'\t'"(docs/internal/$name[.]md)$"
  local result=0 rows=0
  local -A changed=() updated=() mapped=()

  while IFS= read -r -d '' metadata; do
    IFS= read -r -d '' path || die 'Incomplete Git diff record.'
    read -r _ new_mode old_blob new_blob _ <<< "$metadata"
    changed["$path"]=1
    if [[ $new_mode == 100??? && $old_blob != "$new_blob" ]]; then
      updated["$path"]=1
    fi
  done

  while IFS= read -r row || [[ -n $row ]]; do
    [[ -z $row || $row == '#'* ]] && continue
    [[ $row =~ $row_pattern ]] || die "Invalid mapping row in $policy."
    artifact=${BASH_REMATCH[1]} guide=${BASH_REMATCH[2]} anchor=${BASH_REMATCH[3]}
    [[ ! ${mapped[$artifact]+found} ]] || die "Duplicate artifact in $policy: $artifact"
    mapped["$artifact"]=1
    rows=$((rows + 1))
    [[ ${changed[$artifact]+found} ]] || continue

    for path in "$guide" "$anchor"; do
      if [[ ! ${updated[$path]+found} ]]; then
        printf 'Documentation parity: %s changed; update %s in the same range.\n' "$artifact" "$path" >&2
        result=1
      fi
    done
  done < "$policy"
  (( rows > 0 )) || die "Empty mapping: $policy."
  return "$result"
}

self_test() {
  local cli=schemas/configurator-cli.schema.json guide=docs/public/cli.md
  local anchor=docs/internal/CLI_CONTRACT.md unrelated=src/Configurator.Cli/Program.cs
  local packaging=eng/configurator/generated/native-release-capabilities.json
  local package_guide=docs/public/packaging.md package_anchor=docs/internal/PACKAGING.md
  local case_name expected actual diagnostic

  for case_name in neither public-only technical-only both unrelated deleted-anchor shared-anchor; do
    expected=1
    case $case_name in both|unrelated|shared-anchor) expected=0 ;; esac
    actual=0
    diagnostic=$(
      {
        case $case_name in
          unrelated) printf ':100644 100644 old new M\0%s\0' "$unrelated" ;;
          shared-anchor) printf ':100644 100644 old new M\0%s\0' "$packaging" "$package_guide" "$package_anchor" ;;
          *) printf ':100644 100644 old new M\0%s\0' "$cli" ;;
        esac
        case $case_name in
          public-only|both|deleted-anchor) printf ':100644 100644 old new M\0%s\0' "$guide" ;;
        esac
        case $case_name in
          technical-only|both) printf ':100644 100644 old new M\0%s\0' "$anchor" ;;
          deleted-anchor) printf ':100644 000000 old zero D\0%s\0' "$anchor" ;;
        esac
      } | check_parity 2>&1
    ) || actual=$?
    [[ $actual == "$expected" ]] || die "Self-test $case_name: expected $expected, got $actual. $diagnostic"
    printf 'Documentation parity self-test: %s passed.\n' "$case_name"
  done
}

case ${1:-} in
  pull_request)
    verify_commit 'PR base' "${2:-}"
    verify_commit 'PR head' "${3:-}"
    base=$(git --no-replace-objects merge-base "$2" "$3") || die 'No PR merge base available.'
    ;;
  push)
    verify_commit 'Push tip' "${3:-}"
    if [[ ${2:-} == 0000000000000000000000000000000000000000 ]]; then
      printf 'Documentation parity: new branch has no previous tip; no push comparison.\n'
      exit 0
    fi
    verify_commit 'Previous push tip' "${2:-}"
    base=$2
    ;;
  --self-test) self_test; exit 0 ;;
  *) die 'Usage: check-documentation-twins.sh {pull_request|push} BASE_SHA HEAD_SHA, or --self-test.' ;;
esac

# No rename detection: moving a mapped artifact away counts as a removal.
git --no-replace-objects diff --raw -z --no-abbrev --no-renames --no-ext-diff \
  --no-textconv --ignore-submodules=none "$base" "$3" -- | check_parity
