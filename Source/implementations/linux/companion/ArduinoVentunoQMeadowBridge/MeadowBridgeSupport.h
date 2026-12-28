/*
 * Small RPC response helpers for the Meadow VENTUNO Q companion sketch.
 *
 * Kept in a header because the Arduino sketch preprocessor does not generate
 * valid prototypes for function templates placed directly in the .ino file.
 */

#pragma once

#include <Arduino_RouterBridge.h>

template <typename T>
static RpcResponseWrapper<T> rpcSuccess(const T& value) {
    return RpcResponseWrapper<T>(value);
}

template <typename T>
static RpcResponseWrapper<T> rpcError(int code, const char* message) {
    T value{};
    RpcResponseWrapper<T> response(value);
    response.throw_err(code, MsgPack::str_t(message));
    return response;
}
