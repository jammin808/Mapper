# A card with no driver of its maker's: Windows draws on the processor, whatever the card is. The readings as Windows gives them (LabKit.Hardware.psm1), and what they mean.
@{
    Hardware = @{
        windows           = @{ edition = 'Professional'; release = '25H2'; build = '26200'; update = 7462 }
        chassis           = @{ types = @(10) }
        cpu               = @{ name = '13th Gen Intel(R) Core(TM) i7-13700H  '; threads = 20 }
        memory            = @{ bytes = 34019876864 }
        power             = @{ line = 1; battery = 8 }
        power_plan        = @{ id = '381b4222-f694-41f0-9685-ff5bb260df2e' }
        hags              = @{ value = $null }
        smart_app_control = @{ value = 0 }
        pending_restart   = @{ update = $false; servicing = $false; files = $false }
        adapters          = @{ list = @(
                @{ name = 'Microsoft Basic Display Adapter'; device = 'PCI\VEN_10DE&DEV_2820&SUBSYS_13E51043&REV_A1\4&CANARY1&0&0008'; driver = '10.0.26100.1'; error = 0 }
                @{ name = 'Microsoft Basic Render Driver'; device = 'ROOT\BASICRENDER\0000'; driver = '10.0.26100.1'; error = 0 }
                @{ name = 'canaryperson virtual display'; device = 'ROOT\DISPLAY\0000'; driver = '1.0.0.0'; error = 0 }) }
        displays          = @{ list = @(
                @{ name = 'DISPLAY1'; x = 0; y = 0; width = 2560; height = 1600; hz = 165.0031; plug = 2147483648; mirrored = $false }) }
    }
    Says     = @{
        Gpus = ''; Power = 'mains'; Chassis = 'laptop'; Home = $false
        K1 = 'no-gpu'; L4 = 'no-gpu'
    }
}
