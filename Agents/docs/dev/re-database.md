# The reverse-engineering database

The database moved out of this repository into the reverse-engineering database project:

**`F:/LocalExile-RE-Database`** — the tools, the schema, the database and the checks.

| What | Where |
|---|---|
| The design | `F:/LocalExile-RE-Database/docs/re-database.md` |
| The schema | `F:/LocalExile-RE-Database/sql/base/re/` |
| The tools | `F:/LocalExile-RE-Database/scripts/re/re_db.py` |
| The database | `F:/LocalExile-RE-Database/data/re.db` |

```powershell
cd F:/LocalExile-RE-Database
python -I scripts/re/re_db.py build     # compile the findings in this repository into the database
python -I scripts/re/re_db.py check     # is it still what the documents say?
python -I scripts/re/re_db.py golden    # ask it the questions the documents answer
```

The database is derived from the documents in this repository, so a finding written here is picked
up by the next build. A fact that is not written down in a document does not exist, and the
database holds no hand-written rows.
