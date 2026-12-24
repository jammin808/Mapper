# Every line the lab kit knows, once each: the kit's own (K) and docs/round3/PLAN.md section 7's (L), whose ids selfcheck.ps1 holds to
# that table both ways. A line with Why never runs in this kit, on any machine, and Why is the reason its row gives; every other line
# runs where its Needs are met, and Built says whether this version of the kit has the code for it. The texts here are the only free
# text of a line that reaches the evidence folder, so they name no person, machine or address.
#   Needs: gpu, rtx, mains, programs (what the kit's folder must hold), no-show-app, playmap-open.
#   Group: the question a person answers once for all its lines (load, present, watch).
@{
    Lines = @(
        @{ Id = 'K1'; Group = 'load'; Built = $true; Minutes = 9; Needs = @('programs', 'gpu', 'mains', 'no-show-app'); Why = ''
           Question = 'What does PlayMap cost this machine at process class HIGH and at NORMAL, drawing on its own GPU?'
           Environment = 'No window; four 4K60 HAP Q clips into 64 x 36 outputs; alone, then beside a load on every logical processor' }
        @{ Id = 'K2'; Group = 'load'; Built = $true; Minutes = 8; Needs = @('programs', 'gpu', 'mains', 'no-show-app'); Why = ''
           Question = 'What does it cost with the desk open in front?'
           Environment = 'As K1, with PlayMap''s desk attached and in front for the whole of each reading' }
        @{ Id = 'K3'; Group = 'present'; Built = $true; Minutes = 2; Needs = @('programs', 'gpu', 'mains', 'no-show-app'); Why = ''
           Question = 'Which present mode does Windows give an OpenGL window over a whole display?'
           Environment = 'The present bench''s flashing square on the display a person chose' }
        @{ Id = 'K4'; Group = 'present'; Built = $false; Minutes = 2; Needs = @('programs', 'gpu', 'mains', 'no-show-app'); Why = ''
           Question = 'What is the 99th percentile GPU time of a made load at the display''s own size?'
           Environment = 'One output over a whole display playing one 4K60 HAP Q clip' }
        @{ Id = 'K5'; Group = 'watch'; Built = $true; Minutes = 2; Needs = @('programs', 'playmap-open'); Why = ''
           Question = 'Which present mode and what GPU time does the open project get, as it is?'
           Environment = 'Watched only: PlayMap as the person has it open, not armed' }

        @{ Id = 'L1'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Photon latency and missed vblanks, OpenGL against Direct3D 12'
           Environment = 'A photodiode on the screen, an hour a path, on four makes of GPU'
           Why = 'It needs a photodiode on the screen and an hour for each path.' }
        @{ Id = 'L2'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Independent Flip proven for each output'
           Environment = 'A node''s most outputs at once, PresentMon beside STATE'
           Why = 'It needs a node with every output on a display, and evidence from STATE that the OpenGL window does not give.' }
        @{ Id = 'L3'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The desk importing a Direct3D 12 texture and fence'
           Environment = 'The desk on each make of GPU'
           Why = 'The bench for it is not in the tree.' }
        @{ Id = 'L4'; Group = 'present'; Built = $true; Minutes = 2; Needs = @('programs', 'rtx', 'mains', 'no-show-app'); Why = ''
           Question = 'The composition swapchain with Direct3D 12 buffers and a target time'
           Environment = 'An NVIDIA RTX GPU on Windows 11, the present bench on the display a person chose' }
        @{ Id = 'L5'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Two machines locked by RTX PRO Sync'
           Environment = 'Two RTX PRO machines with Sync cards, two outputs each, house sync'
           Why = 'It needs two RTX PRO machines with Sync cards and house sync.' }
        @{ Id = 'L6'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Reflex on the RTX PRO driver'
           Environment = 'An RTX PRO node'
           Why = 'It needs an RTX PRO card and a test program that is not in the kit.' }
        @{ Id = 'L7'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Direct3D 12 video decoding through FFmpeg'
           Environment = 'Three makes of GPU, three codecs at 4K60'
           Why = 'It needs three makes of GPU and test films that are not in the kit.' }
        @{ Id = 'L8'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Spout with Resolume and TouchDesigner'
           Environment = 'An RTX node with both programs'
           Why = 'It needs Resolume and TouchDesigner, and the kit installs nothing.' }
        @{ Id = 'L9'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'A forced GPU reset, and a driver update in a rehearsal'
           Environment = 'A test machine with an NVIDIA card and one with an AMD card'
           Why = 'It breaks the graphics driver on purpose. It is never run on a show laptop.' }
        @{ Id = 'L10'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'What each of the platform''s claims on Windows is worth'
           Environment = 'Installed nodes of three makes, Windows'' own trace as administrator'
           Why = 'It needs an installed PlayMap, an administrator and three makes of machine.' }
        @{ Id = 'L11'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The installed node from a cold boot'
           Environment = 'A clean Windows 11 IoT Enterprise LTSC machine, restarted several times'
           Why = 'It installs PlayMap, sets up automatic sign-in and restarts. It is never run on a show laptop.' }
        @{ Id = 'L12'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The observer of the air, and LATENCY STEP'
           Environment = 'A capture card on an HDMI loop, a photodiode'
           Why = 'It needs a capture card on an HDMI loop and a photodiode.' }
        @{ Id = 'L13'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'HDR10 output'
           Environment = 'An HDR10 display and a light meter'
           Why = 'It needs an HDR10 display and a light meter.' }
        @{ Id = 'L14'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'Two soaks of 72 hours each'
           Environment = 'An RTX PRO node, two outputs'
           Why = 'It takes 72 hours twice.' }
        @{ Id = 'L15'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The same pixels on every make of driver, and crash evidence'
           Environment = 'NVIDIA, AMD and Intel nodes'
           Why = 'It needs three makes of GPU, the test suites and the makers'' tools.' }
        @{ Id = 'L16'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'GPU time for each pass, and processor time against the number of surfaces'
           Environment = 'An RTX node on the Direct3D 12 path'
           Why = 'It needs the test suites, which are not in the kit.' }
        @{ Id = 'L17'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'NDI with its real runtime'
           Environment = 'An RTX node with the NDI runtime'
           Why = 'It needs the NDI runtime, and the kit installs nothing.' }
        @{ Id = 'L18'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The unsigned installer as a person meets it'
           Environment = 'Clean Windows 11 Home and Pro machines'
           Why = 'It needs a clean Windows and a person installing PlayMap by hand.' }
        @{ Id = 'L19'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The desk in a dark room with operators'
           Environment = 'Three operators and a dark room'
           Why = 'It needs three operators and a dark room.' }
        @{ Id = 'L20'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The OpenGL path on Windows drivers after the cut'
           Environment = 'NVIDIA, AMD and Intel nodes'
           Why = 'It needs three makes of GPU, the test suites and an hour''s show on each.' }
        @{ Id = 'L21'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The first ten minutes of a show'
           Environment = 'An RTX PRO node, installed, from a cold boot'
           Why = 'It needs an installed PlayMap and a restart.' }
        @{ Id = 'L22'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'A precise thread time on Windows'
           Environment = 'An RTX PRO node with Memory Integrity on, then off'
           Why = 'It changes a security setting of Windows and restarts.' }
        @{ Id = 'L23'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'A Windows 11 Home node'
           Environment = 'A clean Windows 11 Home install'
           Why = 'It needs a clean Windows and automatic sign-in with a password. It is never run on a show laptop.' }
        @{ Id = 'L24'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'The flat-screen guide on real projectors'
           Environment = 'Two projectors on a flat screen, a camera on a tripod'
           Why = 'It needs two projectors, a screen and a camera on a tripod.' }
        @{ Id = 'L25'; Group = ''; Built = $false; Minutes = 0; Needs = @(); Question = 'A capture card passed through to the air'
           Environment = 'A DeckLink card or a USB capture device, a loop and a photodiode'
           Why = 'It needs a capture card, its driver and a photodiode.' }
    )
}
