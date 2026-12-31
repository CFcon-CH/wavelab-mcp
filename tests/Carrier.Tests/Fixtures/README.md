# S1 synthetic carrier corpus

`CarrierFixtures.cs` builds complete WAV bytes independently of the reader, using a BinaryWriter and fixed sample bytes. No historical audio or WaveLab files are committed, generated at runtime by WaveLab, or needed by the test suite. Each test declares its own expected result.

| Fixture family | Expected result |
| --- | --- |
| PCM mono 48 kHz/16-bit; one matching `JSON_PROBE_COMMENT`, numeric `cue `/`labl`/`note` association; optional opaque `JUNK` and `r64m` | Complete exact JSON bytes, digit sequence unchanged; then correlated typed envelope. |
| Truncation, inconsistent little-endian sizes, chunk padding, wrong PCM, missing/duplicate fields or associated markers, foreign cues and unsupported suffixes | `response_invalid`, no marker or envelope. |
| Root + up to four object/array levels in total, 1,023 and 1,024 UTF-8 bytes; escaped Unicode, controls, separators | Complete payload. The outer envelope counts as level one and outside whitespace counts toward the byte budget. |
| 1,025 UTF-8 bytes; oversized otherwise valid producer result | Reader: `response_invalid`, no envelope. Producer: a small valid `payload_too_large` error envelope with the original correlation fields. |
| Wrong correlation, stale generation, at/after deadline, invalid or partial JSON/UTF-8, duplicate keys, invalid escapes or invalid error shapes | `response_invalid`, no envelope. |

Profile source: all 50 existing Windows `Codex JSON Probe` load-probe exports described by the concept had the same PCM `fmt ` bytes and two NULs inside the target note's declared length. Their legacy JSON is not the S1 envelope; they establish the format and in-chunk alignment variant, not S1 compatibility or a live pass. After the digits, zero or one terminator is allowed. Two NULs are interpreted as terminator + alignment only at an even declared text length; three, the wrong parity and any other suffix are refused. Outside a chunk, an odd chunk requires one separate zero fill byte.

The deterministic malformed corpus runs **100,000 files** with `System.Random` seed **19481**: 25,000 random buffers whose first byte is forced to be non-RIFF and 25,000 cases each that alter a byte of the declared RIFF length, the sample rate or the sole cue ID by a nonzero XOR. The physical length, qualification profile or associated IDs respectively remain unchanged. The expected rejection is independent of the parser. Other corruptions and valid controls are tested separately.
