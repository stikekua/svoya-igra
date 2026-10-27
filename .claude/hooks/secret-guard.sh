#!/usr/bin/env bash
# Secret guard for a PUBLIC repo. Blocks a commit (or the git add/commit that
# would produce one) when it would publish secrets or private infrastructure
# details:
#   - local-only files: .env / *.env / .env.* (except .env.example), secrets.h,
#     CLAUDE.local.md, docs/local/
#   - added lines with passwords, credentialed URIs, S3/MinIO/AWS keys,
#     Telegram bot tokens, private keys, or private (RFC 1918) IP addresses
#
# Two modes:
#   Claude Code PreToolUse hook: reads the hook JSON from stdin; exit 2 blocks.
#   git pre-commit hook:         secret-guard.sh --pre-commit; exit 1 blocks.

mode=claude
[ "${1:-}" = "--pre-commit" ] && mode=git

if [ "$mode" = claude ]; then
  input=$(cat)
  # Fast exit unless this looks like a git add/commit.
  printf '%s' "$input" | grep -Eq '\bgit\b[^"]*\b(add|commit)\b' || exit 0
  cd "${CLAUDE_PROJECT_DIR:-.}" 2>/dev/null || exit 0
fi
git rev-parse --is-inside-work-tree >/dev/null 2>&1 || exit 0

# Paths whose content is never scanned: this script (its patterns would match
# themselves) and vendored third-party libraries.
skip_re='^(\.claude/hooks/secret-guard\.sh|Buttons/libraries/)'

local_only() {
  case "$1" in
    */.env.example|.env.example) return 1 ;;
    .env|*/.env|*.env|.env.*|*/.env.*) return 0 ;;
    secrets.h|*/secrets.h|CLAUDE.local.md|*/CLAUDE.local.md|docs/local/*) return 0 ;;
  esac
  return 1
}

# Patterns for added lines (extended regex, matched case-insensitively).
# Placeholders such as <password> are allowed.
patterns=(
  '(password|pwd)=[^<;"'"'"'[:space:]]'                                  # connection string Password=...
  '(password|passwd|pwd)[a-z_]*[[:space:]]*[:=][[:space:]]*"[^"<]{4,}"' # password = "literal"
  '[a-z][a-z0-9+.-]*://[^/:@[:space:]"]+:[^@/[:space:]"<]+@'            # scheme://user:pass@host
  '(secret|access)[_-]?(access[_-]?)?key[a-z_]*["'"'"']?[[:space:]]*[:=][[:space:]]*["'"'"']?[A-Za-z0-9/+=]{16,}'
  'AKIA[0-9A-Z]{16}'                                                    # AWS access key id
  '[0-9]{8,10}:[A-Za-z0-9_-]{35}'                                       # Telegram bot token
  '-----BEGIN [A-Z ]*PRIVATE KEY-----'
  '(^|[^0-9.])(10\.[0-9]{1,3}|192\.168|172\.(1[6-9]|2[0-9]|3[01]))\.[0-9]{1,3}\.[0-9]{1,3}([^0-9.]|$)'
)

offenders=()

# Report "file: kind" only; never echo the matched value.
scan_lines() { # $1 = label, stdin = unified diff with added lines
  local file="" line
  while IFS= read -r line; do
    case "$line" in
      '+++ b/'*) file=${line#+++ b/}; continue ;;
      '+++ '*|'---'*) continue ;;
      '+'*) ;;
      *) continue ;;
    esac
    [ -z "$file" ] && continue
    printf '%s' "$file" | grep -Eq "$skip_re" && continue
    local p
    for p in "${patterns[@]}"; do
      if printf '%s' "${line#+}" | grep -Eiq -e "$p"; then
        offenders+=("$file ($1: looks like a secret or private address)")
        break
      fi
    done
  done
}

# 1. Staged files: local-only paths, then added lines.
while IFS= read -r f; do
  [ -n "$f" ] && local_only "$f" && offenders+=("$f (local-only file staged)")
done < <(git diff --cached --name-only --diff-filter=ACMR)
scan_lines staged < <(git diff --cached -U0 --diff-filter=ACMR --no-color)

if [ "$mode" = claude ]; then
  # 2. Force-adding an ignored local-only file.
  if printf '%s' "$input" | grep -Eq '\badd\b[^"]*( -f| --force)'; then
    for tok in $(printf '%s' "$input" | sed 's/\\"/ /g; s/"/ /g'); do
      local_only "$tok" && offenders+=("$tok (git add --force)")
    done
  fi

  # 3. The command stages and commits in one go (add -A/./-u, commit -a, or a
  #    path): the staged check above runs too early, so scan the working tree.
  if printf '%s' "$input" | grep -Eiq '\badd\b|\bcommit\b[^"]*( -[a-zA-Z]*a| --all)'; then
    scan_lines "working tree" < <(git diff -U0 --no-color)
    while IFS= read -r f; do
      [ -f "$f" ] || continue
      printf '%s' "$f" | grep -Eq "$skip_re" && continue
      scan_lines "untracked" < <(printf '+++ b/%s\n' "$f"; sed 's/^/+/' "$f")
    done < <(git ls-files -o --exclude-standard)
  fi
fi

[ ${#offenders[@]} -eq 0 ] && exit 0

{
  echo "BLOCKED by .claude/hooks/secret-guard.sh: this would publish secrets or private details (public repo):"
  printf '  - %s\n' "${offenders[@]}" | sort -u
  echo "Keep secrets in the gitignored .env (template: .env.example), firmware secrets in secrets.h,"
  echo "and infrastructure notes in CLAUDE.local.md or docs/local/. Unstage with: git restore --staged <file>"
} >&2
[ "$mode" = git ] && exit 1
exit 2
