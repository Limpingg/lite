# UI stress test

Opens the real window again and again and uses it at random: clicks, keys, wheel, drags, resizing, page changes, game
switches, dialogs and menus. Each round has its own seed, so a problem can be repeated. It reports errors, a window that
stops answering, text that does not fit, overlapping controls, GDI object and memory growth, and page drawing times.

It presses every button, APPLY and DELETE included. Run it only under Wine in a throwaway prefix, never on a PC in use.
It is not part of the released exe.

    dotnet publish src/LiteSynapse/LiteSynapse.csproj -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:UiStress=true -o <folder>
    wine LiteSynapse.exe uistress <first seed> <rounds> <actions per round>
    wine LiteSynapse.exe uibench <times>      (how long each page takes to open)
