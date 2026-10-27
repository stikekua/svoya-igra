#!/usr/bin/env bash
# PreToolUse guard: block `git add` / `git commit` when an appsettings*.json
# that would be committed contains a password (Password= / Pwd=), or when a
# .env file (other than .env.example) is staged or force-added.
# Reads the hook JSON from stdin; exit 2 blocks the tool call.

input=$(cat)

# Fast exit unless this looks like a git add/commit.
printf '%s' "$input" | grep -Eq '\bgit\b[^"]*\b(add|commit)\b' || exit 0

cd "${CLAUDE_PROJECT_DIR:-.}" 2>/dev/null || exit 0
git rev-parse --is-inside-work-tree >/dev/null 2>&1 || exit 0

secret_re='(password|pwd)[[:space:]]*='
offenders=()

# 1. Staged copies (what a plain `git commit` would record).
while IFS= read -r f; do
  [ -n "$f" ] && git show ":$f" 2>/dev/null | grep -Eiq "$secret_re" && offenders+=("$f (staged)")
done < <(git diff --cached --name-only --diff-filter=ACMR -- '*appsettings*.json')

# 1b. Any staged .env file (secrets live there by design); .env.example is the committed template.
while IFS= read -r f; do
  case "$(basename "$f")" in
    .env.example) ;;
    .env|*.env|.env.*) offenders+=("$f (staged .env file)") ;;
  esac
done < <(git diff --cached --name-only --diff-filter=ACMR)

# 1c. Force-adding an ignored .env file.
if printf '%s' "$input" | grep -Eq '\badd\b[^"]*( -f| --force)' &&
   printf '%s' "$input" | sed 's/\.env\.example//g' | grep -Eq '(^|[ /"])[^ "]*\.env([ "]|$)'; then
  offenders+=(".env (git add --force)")
fi

# 2. Working-tree copies, when the command stages broadly or names appsettings:
#    git add -A/--all/-u/., git commit -a/--all/-am, or an explicit appsettings path.
if printf '%s' "$input" | grep -Eiq '\badd\b[^"]*( -A| --all| -u| --update| \.( |"|$)|\*)|\bcommit\b[^"]*( -[a-zA-Z]*a| --all)|appsettings'; then
  while IFS= read -r f; do
    [ -n "$f" ] && [ -f "$f" ] && grep -Eiq "$secret_re" "$f" && offenders+=("$f (working tree)")
  done < <(git ls-files -m -o --exclude-standard -- '*appsettings*.json')
fi

[ ${#offenders[@]} -eq 0 ] && exit 0

{
  echo "BLOCKED by .claude/hooks/secret-guard.sh: secrets would be committed:"
  printf '  - %s\n' "${offenders[@]}"
  echo "Keep the connection string in the gitignored .env (ConnectionStrings__SvoyaIgraDbContext=...),"
  echo "and unstage the file (git restore --staged <file>). Do not commit credentials."
} >&2
exit 2
