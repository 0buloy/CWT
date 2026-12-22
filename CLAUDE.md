# EasyWT project notes

- Read `docs/decisions.md` before changing any business rule. It records where the build differs from the FDS.
- Work in the stage order in `README.md`. Each stage needs the user's approval before the next starts.
- Never commit real TINs, names, certificates, DAT files or the FDS. Samples must be synthetic.
- Business rules belong in Dataverse Custom APIs, not in canvas formulas, flows or the agent.
- The agent must have no tool that approves, rejects or edits a certificate.
- `prototype/` is a UI reference with made-up data, not production code.
