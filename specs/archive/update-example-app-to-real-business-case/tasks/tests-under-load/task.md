# Check the test run under load and the list of changes in the API draft

The root test run failed now and then under load. **Most of it is corrected already**, in attempts 2 and 3 of `remove-example-app`. That Task could not close the note, and nobody has shown a run on a busy machine since the three Tasks before this one changed the code. This Task shows it and corrects what is left.

**Already corrected, do not do it again**

| Failure | Cause | Correction |
|---|---|---|
| Split services, "Receiver 'availability' gave no usable answer" | Tokens took longer than 2 s; too few threads | 30 s in the test hosts, 128 threads, four collections at once |
| `OutboxDeliveryWorkerTests` | Rows were read before the worker had stored them | The test waits for the rows |
| `U5_HostsStartingTogether...` | The audit record of a failure has a limit of 5 s | 60 s in `IamTestHost` |

## Scope

**1. Tests under load**

- Run the root `dotnet test --no-build` at least three times in a row, one of them while the processor is busy with other work. Say how you made the load. Leave some processor time and memory free, so that the machine stays usable.
- For a failure: **find the cause first**, with the inner exception or a log, then correct the test. `ServicesFailureTests` and `ServiceHostTests` still measure time with the real limits of the product. Services now keep their token, so look whether their wide upper bounds can be tighter again.
- **Do not** raise a limit of the product, skip a test, or repeat a failed one automatically.
- **No change of `.github/workflows/`**, also not `-m:`. Changing the pipeline needs the owner's approval. If a run cannot be made reliable without it, raise a decision request with your numbers.
- When all runs pass and no cause is left, changing nothing is a good result.

**2. List of changes in the API draft**

"What changes for existing applications" now names redirects, the cut `detail` and the kept token. Compare the list with the public API and the behaviour that this branch changed in `src/` against `main`. Report what is still missing or wrong in your feedback, with the text you propose. Each entry must also be in the package reference or guide that it concerns; correct those documents here.

## Verification

- `dotnet build`, then the runs above, each with its result, number of tests and duration
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
- CI was not run for this branch so far. If it has run, name the result.
