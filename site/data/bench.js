window.DUNGAW_BENCH = {
    "date":  "2026-12-20",
    "machine":  {
                    "cpu":  "11th Gen Intel(R) Core(TM) i5-11400H @ 2.70GHz",
                    "threads":  12,
                    "ramGB":  16,
                    "windows":  "Microsoft Windows 11 Pro 26100"
                },
    "method":  {
                   "runs":  3,
                   "openGapSec":  4,
                   "settleSec":  30,
                   "sampleSec":  60,
                   "memory":  "Working set (private), summed over the browser\u0027s process tree, averaged every 5 s",
                   "idleCpu":  "Share of the whole CPU used by the same process tree over the sample, with no input",
                   "installed":  "Installed program on disk; for Chromium browsers the current version only",
                   "blank":  "The same, just opened with the browser\u0027s own new tab and nothing else",
                   "profiles":  "Fresh profile, default settings, after one warm-up launch"
               },
    "sites":  [
                  "https://www.youtube.com/",
                  "https://github.com/",
                  "https://www.reddit.com/",
                  "https://www.nytimes.com/",
                  "https://www.amazon.com/",
                  "https://www.theverge.com/",
                  "https://developer.mozilla.org/en-US/docs/Web/JavaScript",
                  "https://stackoverflow.com/questions",
                  "https://news.ycombinator.com/",
                  "https://en.wikipedia.org/wiki/Window"
              ],
    "browsers":  [
                     {
                         "name":  "Dungaw",
                         "version":  "1.1.27",
                         "installedMB":  89,
                         "memoryMB":  1047,
                         "idleCpu":  1.52,
                         "blankMemoryMB":  141,
                         "blankIdleCpu":  0.02,
                         "runs":  [
                                      {
                                          "memoryMB":  949,
                                          "idleCpu":  1.52,
                                          "processes":  21,
                                          "appMemoryMB":  149,
                                          "appIdleCpu":  0.01,
                                          "blankMemoryMB":  144,
                                          "blankIdleCpu":  0.02
                                      },
                                      {
                                          "memoryMB":  1090,
                                          "idleCpu":  2.01,
                                          "processes":  22,
                                          "appMemoryMB":  150,
                                          "appIdleCpu":  0.04,
                                          "blankMemoryMB":  141,
                                          "blankIdleCpu":  0
                                      },
                                      {
                                          "memoryMB":  1047,
                                          "idleCpu":  1.47,
                                          "processes":  22,
                                          "appMemoryMB":  149,
                                          "appIdleCpu":  0.01,
                                          "blankMemoryMB":  141,
                                          "blankIdleCpu":  0.02
                                      }
                                  ],
                         "appMemoryMB":  149,
                         "appIdleCpu":  0.01,
                         "downloadMB":  47,
                         "updateMB":  5.1
                     },
                     {
                         "name":  "Chrome",
                         "measured":  "2026-12-02",
                         "version":  "158.0.8127.91",
                         "installedMB":  525,
                         "memoryMB":  1693,
                         "idleCpu":  1.57,
                         "blankMemoryMB":  202,
                         "blankIdleCpu":  0.07,
                         "runs":  [
                                      {
                                          "memoryMB":  1778,
                                          "idleCpu":  1.63,
                                          "processes":  47,
                                          "blankMemoryMB":  181,
                                          "blankIdleCpu":  0.07
                                      },
                                      {
                                          "memoryMB":  1693,
                                          "idleCpu":  1.57,
                                          "processes":  37,
                                          "blankMemoryMB":  202,
                                          "blankIdleCpu":  0.08
                                      },
                                      {
                                          "memoryMB":  1661,
                                          "idleCpu":  1.49,
                                          "processes":  37,
                                          "blankMemoryMB":  203,
                                          "blankIdleCpu":  0.05
                                      }
                                  ]
                     },
                     {
                         "name":  "Brave",
                         "version":  "159.1.101.67",
                         "installedMB":  1116,
                         "memoryMB":  1247,
                         "idleCpu":  1.68,
                         "blankMemoryMB":  166,
                         "blankIdleCpu":  0.07,
                         "runs":  [
                                      {
                                          "memoryMB":  1208,
                                          "idleCpu":  2.47,
                                          "processes":  21,
                                          "blankMemoryMB":  170,
                                          "blankIdleCpu":  0.05
                                      },
                                      {
                                          "memoryMB":  1281,
                                          "idleCpu":  1.68,
                                          "processes":  21,
                                          "blankMemoryMB":  164,
                                          "blankIdleCpu":  0.07
                                      },
                                      {
                                          "memoryMB":  1247,
                                          "idleCpu":  1.47,
                                          "processes":  21,
                                          "blankMemoryMB":  166,
                                          "blankIdleCpu":  0.07
                                      }
                                  ]
                     },
                     {
                         "name":  "Helium",
                         "version":  "159.0.8154.112",
                         "installedMB":  430,
                         "memoryMB":  1268,
                         "idleCpu":  1.17,
                         "blankMemoryMB":  201,
                         "blankIdleCpu":  0.06,
                         "runs":  [
                                      {
                                          "memoryMB":  1210,
                                          "idleCpu":  1.17,
                                          "processes":  22,
                                          "blankMemoryMB":  202,
                                          "blankIdleCpu":  0.05
                                      },
                                      {
                                          "memoryMB":  1285,
                                          "idleCpu":  1.17,
                                          "processes":  21,
                                          "blankMemoryMB":  201,
                                          "blankIdleCpu":  0.06
                                      },
                                      {
                                          "memoryMB":  1268,
                                          "idleCpu":  1.43,
                                          "processes":  22,
                                          "blankMemoryMB":  201,
                                          "blankIdleCpu":  0.07
                                      }
                                  ]
                     }
                 ],
    "missing":  [
                    "Edge"
                ]
};
