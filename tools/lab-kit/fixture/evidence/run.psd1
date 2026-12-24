# A made-up run for selfcheck.ps1: what the kit's parts hand to the writer, and the names a made-up machine goes by. The machine, its
# user and its addresses are canaries: they are in no reading here, and each test that puts one in expects the writer or the search to
# find it. expected/ is the folder this run makes, byte for byte, in Windows PowerShell and in PowerShell 7.
@{
    Run      = @{ version = '0.2.0.521'; commit = '0123456789abcdef0123456789abcdef01234567'; run = 'lab-20261224-canary'; practice = $true
        answered_by = 'a file'; started_utc = '2026-12-24 10:00:00Z'; ended_utc = '2026-12-24 10:09:30Z' }
    Hardware = @{
        windows           = @{ read = $true; edition = 'Core'; home = $true; release = '25H2'; build = '26200.7462' }
        chassis           = @{ read = $true; value = 'laptop' }
        cpu               = @{ read = $true; name = 'Intel(R) Core(TM) i7-13700H CPU @ 2.40GHz'; threads = 20 }
        memory            = @{ read = $true; gigabytes = 31.7 }
        power             = @{ read = $true; source = 'mains'; battery = $true }
        power_plan        = @{ read = $true; value = 'balanced' }
        hags              = @{ read = $true; value = 'on' }
        smart_app_control = @{ read = $true; value = 'evaluating' }
        pending_restart   = @{ read = $true; items = @() }
        adapters          = @{ read = $true; items = @(
                @{ kind = 'gpu'; vendor = 'NVIDIA'; name = 'NVIDIA GeForce RTX 4070 Laptop GPU'; vendor_id = '10de'; device_id = '2820'; driver = '32.0.15.6094' }
                @{ kind = 'other'; vendor = 'other'; name = 'A virtual display adapter'; vendor_id = $null; device_id = $null; driver = $null }) }
        displays          = @{ read = $false; items = @() }
        programs          = @(@{ name = 'PlayMap.exe'; sha256 = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' })
    }
    # K1 alone ran; every other line takes its reason from the table.
    K1       = @{ id = 'K1'; result = 'PASS'; reason = $null; argv = @('<kit>/probe/PlayMap.PriorityProbe.exe', 'leg', '--out', '<raw>/K1', '--run', '10')
        started_utc = '2026-12-24 10:00:10Z'; ended_utc = '2026-12-24 10:09:00Z'; target = $null; files = @(); notes = @()
        figures = @(@{ name = 'high.alone.node_processors'; value = 0.412; unit = 'processors' }) }
    Legs     = @(
        @{ place = 1; kind = 'baseline'; counted = $true; started_utc = '2026-12-24 10:00:10Z'; processors = 20; beside_late_p99_ms = 0.31 }
        @{ place = 10; kind = 'node-high'; counted = $true; started_utc = '2026-12-24 10:01:20Z'; class_asked = 'high'; class_at_work = 'High'; class_at_end = 'High'
            renderer = 'NVIDIA GeForce RTX 4070 Laptop GPU/PCIe/SSE2 4.6.0 NVIDIA 560.94'; processors = 20; node_processors = 0.412; fps_at_end = 59.9; output_late_10s = 0
            words = 'a column the kit does not keep' }
    )
    Own      = @{ Names = @('canaryperson', 'CANARY-PC', 'bo', 'User'); Addresses = @('10.11.12.13', 'fe80::11:22ff:fe33:4455', '00:11:22:33:44:55') }
}
