module Commands.Version

let private getVersion () =
    let assembly = System.Reflection.Assembly.GetEntryAssembly()
    let attrs = assembly.GetCustomAttributes(typeof<System.Reflection.AssemblyInformationalVersionAttribute>, false)
    match attrs |> Array.tryHead with
    | Some attr -> (attr :?> System.Reflection.AssemblyInformationalVersionAttribute).InformationalVersion
    | None -> "unknown"

let run () =
    printfn $"furst {getVersion ()}"
    0
