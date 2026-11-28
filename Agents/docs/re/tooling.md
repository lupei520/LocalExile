# Reverse-engineering tooling

The toolchain moved out of this repository into the reverse-engineering database project:

**`F:/LocalExile-RE-Database`** — the tools that read the client, the data they produce, and the
database that compiles the findings.

| What | Where |
|---|---|
| The manual | `F:/LocalExile-RE-Database/docs/tooling.md` |
| The tools | `F:/LocalExile-RE-Database/scripts/re/` |
| The database | `F:/LocalExile-RE-Database/` (`python -I F:/LocalExile-RE-Database/scripts/re/re_db.py build`) |
| The decompiled client | `F:/LocalExile-RE-Database/Tools/re/out/` |

The findings stay here, in `Agents/docs/re/` and `Agents/docs/protocol/`: they are what the
protocol reference and the roadmap cite, and the database is compiled from them.

Run the commands in the manual from the project's root, not from this repository's.
