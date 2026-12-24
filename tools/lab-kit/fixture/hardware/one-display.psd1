# A desktop with one card, not NVIDIA's, one display, no battery and a power plan somebody made. The readings as Windows gives them (LabKit.Hardware.psm1), and what they mean.
@{
    Hardware = @{
        windows           = @{ edition = 'Professional'; release = '25H2'; build = '26200'; update = 7462 }
        chassis           = @{ types = @(3) }
        cpu               = @{ name = '13th Gen Intel(R) Core(TM) i7-13700H  '; threads = 20 }
        memory            = @{ bytes = 34019876864 }
        power             = @{ line = 1; battery = 128 }
        power_plan        = @{ id = '11111111-2222-3333-4444-555555555555' }
        hags              = @{ value = 1 }
        smart_app_control = @{ value = $null }
        pending_restart   = @{ update = $false; servicing = $false; files = $false }
        adapters          = @{ list = @(
                @{ name = 'Intel(R) Iris(R) Xe Graphics'; device = 'PCI\VEN_8086&DEV_A7A0&SUBSYS_13E51043&REV_04\3&CANARY2&0&10'; driver = '32.0.101.6078'; error = 0 }) }
        displays          = @{ list = @(
                @{ name = 'DISPLAY1'; x = 0; y = 0; width = 2560; height = 1600; hz = 165.0031; plug = 2147483648; mirrored = $false }) }
    }
    Says     = @{
        Gpus = 'Intel(R) Iris(R) Xe Graphics'; Power = 'mains'; Chassis = 'desktop'; Home = $false
        K1 = ''; L4 = 'no-rtx'
    }
}
