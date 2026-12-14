# smart (vendored)

Copy of `golang.getoutline.org/sdk/x/smart` from Outline SDK **x/v0.4.0**
(https://github.com/OutlineFoundation/outline-sdk, formerly Jigsaw-Code/outline-sdk, commit
`ec7210b00166af686809e39a54876ac34a85e5ab`), Apache License 2.0 (see `LICENSE`).

Only change: `cname_unix.go` (cgo `res_query`) is not copied and the `!unix` build constraint was removed
from `cname.go`, so the engine builds with `CGO_ENABLED=0` as a static binary for Windows and for the
Android ABIs (run as an executable like the other engines). Tests are not copied.
