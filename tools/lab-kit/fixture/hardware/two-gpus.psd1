# A laptop with Intel's and NVIDIA's cards and a second display. The readings as Windows gives them (LabKit.Hardware.psm1), and what they mean.
@{
    Hardware = @{
        windows           = @{ edition = 'Professional'; release = '25H2'; build = '26200'; update = 7462 }
        chassis           = @{ types = @(10) }
        cpu               = @{ name = '13th Gen Intel(R) Core(TM) i7-13700H  '; threads = 20 }
        memory            = @{ bytes = 34019876864 }
        power             = @{ line = 1; battery = 8 }
        power_plan        = @{ id = '381b4222-f694-41f0-9685-ff5bb260df2e' }
        hags              = @{ value = 2 }
        smart_app_control = @{ value = 0 }
        pending_restart   = @{ update = $true; servicing = $false; files = $false }
        adapters          = @{ list = @(
                @{ name = 'Intel(R) Iris(R) Xe Graphics'; device = 'PCI\VEN_8086&DEV_A7A0&SUBSYS_13E51043&REV_04\3&CANARY2&0&10'; driver = '32.0.101.6078'; error = 0 }
                @{ name = 'NVIDIA GeForce RTX 4070 Laptop GPU'; device = 'PCI\VEN_10DE&DEV_2820&SUBSYS_13E51043&REV_A1\4&CANARY1&0&0008'; driver = '32.0.15.6094'; error = 0 }) }
        displays          = @{ list = @(
                @{ name = 'DISPLAY1'; x = 0; y = 0; width = 2560; height = 1600; hz = 165.0031; plug = 2147483648; mirrored = $false }
                @{ name = 'DISPLAY2'; x = 2560; y = -200; width = 3840; height = 2160; hz = 59.94; plug = 5; mirrored = $false }) }
    }
    Says     = @{
        Gpus = 'Intel(R) Iris(R) Xe Graphics; NVIDIA GeForce RTX 4070 Laptop GPU'; Power = 'mains'; Chassis = 'laptop'; Home = $false
        K1 = ''; L4 = ''
    }
}
