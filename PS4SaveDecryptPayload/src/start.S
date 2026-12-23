.intel_syntax noprefix

.section .text.entry, "ax"
.global _start
_start:
    push rbp
    mov rbp, rsp
    and rsp, -16

    lea rdi, [rip + __bss_start]
    lea rcx, [rip + __bss_end]
    sub rcx, rdi
    xor al, al
    rep stosb

    call payload_main

    mov rsp, rbp
    pop rbp
    ret
