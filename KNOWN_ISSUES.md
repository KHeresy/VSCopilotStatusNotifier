# Known Issues

## Limited State Detection Coverage

Current status notifications are based on previously collected log scenarios and event formats, not a complete status API. Unseen scenarios, tool types, event sequences, or changes to the log format may cause missed notifications, misclassification, or states that do not update correctly.

## False Positives When Tool Permissions Are Set to Allow All

When tools are set to allow all, permission events may be written or read across polling intervals, causing the notifier to incorrectly infer that it is waiting for authorization and display a notification or overlay.

Because the logs do not provide the current mode, there is no way to confirm in advance whether the session is set to allow all. At present, no stable solution has been found.