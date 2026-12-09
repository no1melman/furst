{ lib, stdenv, cmake, ninja, protobuf, abseil-cpp, gtest, llvm, src, version }:

stdenv.mkDerivation {
  pname = "furstc";
  inherit version src;

  sourceRoot = "source/backend";
  postUnpack = "chmod u+w source";

  nativeBuildInputs = [ cmake ninja protobuf ];
  buildInputs = [ protobuf abseil-cpp gtest llvm ];

  cmakeFlags = [
    "-DCMAKE_BUILD_TYPE=Release"
    "-DFURST_RT_INSTALL_PATH=${placeholder "out"}/lib/libfurst_rt.a"
  ];
  ninjaFlags = [ "furstc" "furst_rt" ];

  installPhase = ''
    runHook preInstall
    install -Dm755 furstc $out/bin/furstc
    install -Dm644 libfurst_rt.a $out/lib/libfurst_rt.a
    runHook postInstall
  '';

  meta = {
    description = "Furst compiler backend (.fso to native) and runtime library";
    mainProgram = "furstc";
    platforms = lib.platforms.linux;
    license = with lib.licenses; [ mit asl20 ];
  };
}
