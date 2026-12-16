; USB 3.0 纯裁剪模式把主机的格式 1 映射为固件内部的 NV12 格式 3。
; USB 2.0 及其他格式直接保留主机的选择。
    LCALL FN_HANDLE
    LCALL FN_SPEED
    MOV   R7, A
    MOV   DPTR, #0x130A     ; UVC SET_CUR 的 bFormatIndex
    MOVX  A, @DPTR
    CJNE  R7, #0x05, store_fmt
    CJNE  A, #0x01, store_fmt
    MOV   A, #0x03
store_fmt:
    MOV   DPTR, #FMT_XDATA
    MOVX  @DPTR, A
    RET
