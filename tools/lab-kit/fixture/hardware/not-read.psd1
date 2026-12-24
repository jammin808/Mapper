# A computer where Windows would not say what the graphics card, the displays and the power are. The readings as Windows gives them (LabKit.Hardware.psm1), and what they mean.
@{
    Hardware = @{
        windows           = @{ edition = 'Professional'; release = '25H2'; build = '26200'; update = 7462 }
        chassis           = @{ types = @(10) }
        cpu               = @{ name = '13th Gen Intel(R) Core(TM) i7-13700H  '; threads = 20 }
        memory            = @{ bytes = 34019876864 }
        power             = @{ line = 255; battery = 255 }
        power_plan        = @{ id = '381b4222-f694-41f0-9685-ff5bb260df2e' }
        hags              = @{ value = 7 }
        smart_app_control = @{ value = 0 }
        pending_restart   = @{ update = $false; servicing = $false; files = $false }
        adapters          = $null
        displays          = $null
    }
    Says     = @{
        Gpus = 'not read'; Power = 'not read'; Chassis = 'laptop'; Home = $false
        K1 = 'gpu-not-read'; L4 = 'gpu-not-read'
    }
}
